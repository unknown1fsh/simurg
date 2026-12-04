using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Toolbox.Leftovers;

internal sealed class LeftoverProvider(string id, ActionScope scope) : IActionProvider
{
    public ActionDescriptor Descriptor { get; } = new(
        new ActionId(id),
        ActionCategory.Toolbox,
        new LocalizedText(ToolboxText.Title(id)),
        new LocalizedText(ToolboxText.Description(id)),
        RiskLevel.Moderate,
        Reversibility.ReversibleViaQuarantine,
        scope,
        requiresReboot: false,
        requiresRestorePoint: true,
        OsRequirement.Windows10V22H2OrLater);

    public IMaintenanceAction Create(ActionEnvironment environment) => new LeftoverAction(Descriptor, environment);
}

/// <summary>
/// Kaldırma sonrası artıklar (ADR-0020 §4). Yalnızca az önce kaldırılan programa (ipucu) adıyla eşleşen ve hiçbir kurulu
/// şeyin kullanmadığı adaylar listelenir; ipucu yoksa bulgu yoktur. Hedefsiz "sahipsiz klasör" taraması gerçek makinede
/// oyun kayıtlarını, taşınabilir programları ve geliştirici önbelleklerini de getirdiği için bilinçli olarak yapılmaz.
/// Tam ad eşleşmesi Low risktir ve ön seçilir; içerme eşleşmesi Moderate'tir ve seçilmez. Klasörlerin dosyaları karantinaya
/// taşınır (boş iskelet kalır); registry anahtarları silinmeden önce anlık görüntü + <c>.reg</c> olarak yedeklenir.
/// </summary>
internal sealed class LeftoverAction(ActionDescriptor descriptor, ActionEnvironment environment) : IMaintenanceAction
{
    /// <summary>Boyut hesabı ve taşıma için bir klasörde en fazla bu kadar girdi gezilir; aşan klasör ayrıntılı gösterilmez.</summary>
    internal const int MaxEntriesPerFolder = 200_000;

    private readonly Dictionary<FindingId, LeftoverCandidate> _planned = [];

    public ActionDescriptor Descriptor { get; } = descriptor;

    public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        progress?.Report(new ActionProgress(0, 1, null));
        var hint = context.Hint?.Value;
        var candidates = (hint is null ? [] : LeftoverScanner.Find(Descriptor.Scope, environment, context, ct))
            .Where(c => c.Match(hint) > 0)
            .OrderByDescending(c => c.Match(hint))
            .ThenBy(static c => c.Location, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _planned.Clear();
        var findings = new List<Finding>();
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var exact = candidate.Match(hint) == 2;
            var isFolder = candidate.Kind == LeftoverKind.Folder;
            var id = new FindingId((isFolder ? "folder:" : "key:") + Hash(candidate.Location));
            _planned[id] = candidate;
            Gain gain = isFolder && FolderSize(context.FileSystem, candidate.Location) is { } size ? new BytesGain(size, Certainty.Measured) : new NoGain();
            findings.Add(new Finding(
                id,
                new LocalizedText(isFolder ? ToolboxText.LeftoverFolder : ToolboxText.LeftoverKey, [candidate.Location]),
                new LocalizedText(exact ? ToolboxText.LeftoverWhyMatch : ToolboxText.LeftoverWhyPartial, [hint!]),
                exact ? RiskLevel.Low : RiskLevel.Moderate,
                gain,
                [new Evidence(isFolder ? EvidenceKind.DirectoryPath : EvidenceKind.RegistryKey, candidate.Location)],
                selectedByDefault: exact));
        }

        progress?.Report(new ActionProgress(1, 1, null));
        return Task.FromResult(new AnalysisResult(AnalysisId.New(), Descriptor.Id, context.Clock.UtcNow, findings, []));
    }

    public Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(selection);
        var items = selection
            .Where(_planned.ContainsKey)
            .Select(id => new PreviewItem(
                id,
                _planned[id].Kind == LeftoverKind.Folder ? PreviewOperation.QuarantineFile : PreviewOperation.DeleteRegistryKey,
                _planned[id].Location,
                analysis.Findings.First(f => f.Id == id).Risk))
            .ToList();
        return Task.FromResult(new PreviewResult(analysis.Id, items, items.Count, Descriptor.RequiresRestorePoint, Descriptor.RequiresReboot));
    }

    public async Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(journal);
        var selected = plan.SelectedFindings.Where(f => _planned.ContainsKey(f.Id)).ToList();
        var outcomes = new List<ItemOutcome>();
        for (var i = 0; i < selected.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var candidate = _planned[selected[i].Id];
            progress?.Report(new ActionProgress(i, selected.Count, candidate.Location));
            outcomes.Add(candidate.Kind == LeftoverKind.Folder
                ? await QuarantineFolderAsync(selected[i].Id, candidate, plan.Changeset, journal, ct).ConfigureAwait(false)
                : await DeleteKeyAsync(selected[i].Id, candidate, plan.Changeset, journal, ct).ConfigureAwait(false));
        }

        progress?.Report(new ActionProgress(selected.Count, selected.Count, null));
        return new ApplyResult(plan.Changeset, outcomes);
    }

    public Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(result);
        return Task.FromResult(new VerifyResult(result.Changeset, result.Items.All(static i => i.Status != ItemStatus.Failed), []));
    }

    public Task<RollbackResult> RollbackAsync(ChangesetId changeset, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct) =>
        throw new NotSupportedException("Leftover removal is rolled back by the engine's RollbackService from journal records.");

    private async Task<ItemOutcome> QuarantineFolderAsync(FindingId id, LeftoverCandidate candidate, ChangesetId changeset, IChangeJournal journal, CancellationToken ct)
    {
        var authorization = new PathAuthorization(environment.PathPolicy, [candidate.Location]);
        var files = Files(environment.FileSystem, candidate.Location).ToList();
        var moved = 0;
        long bytes = 0;
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var planned = environment.Quarantine.Plan(changeset, file.FullPath, authorization);
            if (planned.Plan is not { } quarantinePlan)
            {
                continue;
            }

            var change = await journal.PrepareAsync(changeset, new FileQuarantined(file.FullPath, quarantinePlan.QuarantinePath, quarantinePlan.Size), ct).ConfigureAwait(false);
            await using (change.ConfigureAwait(false))
            {
                var executed = await environment.Quarantine.ExecuteAsync(quarantinePlan, authorization, ct).ConfigureAwait(false);
                if (executed.Operation.Succeeded)
                {
                    await change.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                    moved++;
                    bytes += quarantinePlan.Size;
                }
                else if (executed.Operation.Status == FileOpStatus.Failed)
                {
                    await change.FailAsync($"{executed.Operation.Status} {executed.Operation.Win32Error}", CancellationToken.None).ConfigureAwait(false);
                }
            }
        }

        var counts = new[] { moved.ToString(CultureInfo.InvariantCulture), files.Count.ToString(CultureInfo.InvariantCulture) };
        return moved == files.Count
            ? new ItemOutcome(id, files.Count == 0 ? ItemStatus.Skipped : ItemStatus.Applied, candidate.Location, new LocalizedText(ToolboxText.LeftoverMoved, counts), bytes)
            : new ItemOutcome(id, ItemStatus.Failed, candidate.Location, new LocalizedText(ToolboxText.LeftoverPartial, counts), bytes);
    }

    private async Task<ItemOutcome> DeleteKeyAsync(FindingId id, LeftoverCandidate candidate, ChangesetId changeset, IChangeJournal journal, CancellationToken ct)
    {
        var key = candidate.Key!;
        var controls = environment.RequiredControls;
        if (controls.RegistryPolicy.Evaluate(key, null) is { } reason)
        {
            return new ItemOutcome(id, ItemStatus.Skipped, candidate.Location, new LocalizedText(ToolboxText.LeftoverDenied, [reason]));
        }

        if (!controls.Registry.KeyExists(key))
        {
            return new ItemOutcome(id, ItemStatus.Skipped, candidate.Location);
        }

        var (snapshot, audit) = await controls.RequiredKeyBackup.BackupAsync(changeset, key, ct).ConfigureAwait(false);
        var change = await journal.PrepareAsync(changeset, new RegistryKeyDeleted(key, snapshot, audit), ct).ConfigureAwait(false);
        await using (change.ConfigureAwait(false))
        {
            controls.Registry.DeleteKeyTree(key);
            await change.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return new ItemOutcome(id, ItemStatus.Applied, candidate.Location);
    }

    /// <summary>Reparse point ve bulut yer tutucularına inilmez; sınırı aşan klasörde boyut bilinmez (<c>null</c>).</summary>
    private static long? FolderSize(IReadOnlyFileSystem fs, string folder)
    {
        long total = 0;
        var count = 0;
        foreach (var file in Files(fs, folder))
        {
            if (++count > MaxEntriesPerFolder)
            {
                return null;
            }

            total += file.Length;
        }

        return total;
    }

    private static IEnumerable<FileSystemEntry> Files(IReadOnlyFileSystem fs, string folder)
    {
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.Count > 0)
        {
            foreach (var entry in fs.EnumerateEntries(pending.Pop()))
            {
                if (entry.IsReparsePoint || entry.IsCloudPlaceholder)
                {
                    continue;
                }

                if (entry.IsDirectory)
                {
                    pending.Push(entry.FullPath);
                }
                else
                {
                    yield return entry;
                }
            }
        }
    }

    /// <summary>Bulgu kimliği yol içeremez; kararlı kısa özet kullanılır.</summary>
    private static string Hash(string location) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(location.ToUpperInvariant())))[..16].ToLower(CultureInfo.InvariantCulture);
}
