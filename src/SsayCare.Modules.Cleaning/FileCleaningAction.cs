using System.Globalization;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Rules;

namespace SsayCare.Modules.Cleaning;

/// <summary>
/// Dosya tabanlı temizlik eylemi. Her örnek tek bir analize aittir (Engine her Analyze için yeni örnek oluşturur);
/// Apply yalnızca bu örneğin taradığı dosyalara dokunur ve her dosyayı uygulamadan önce yeniden doğrular.
/// </summary>
internal sealed class FileCleaningAction(ActionDescriptor descriptor, ActionEnvironment environment, Func<ActionEnvironment, IReadOnlyFileSystem, IReadOnlyList<CleaningTarget>> resolveTargets)
    : IMaintenanceAction
{
    private const int ProgressInterval = 250;
    private const int MaxVerifyMismatches = 100;

    private readonly Dictionary<FindingId, (CleaningTarget Target, List<ScannedFile> Files)> _scanned = [];
    private readonly List<string> _removed = [];
    private bool _analyzed;

    public ActionDescriptor Descriptor { get; } = descriptor;

    public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_analyzed)
        {
            throw new InvalidOperationException("A cleaning action instance analyzes exactly once.");
        }

        _analyzed = true;
        var targets = resolveTargets(environment, context.FileSystem).Where(IsWithinCallerScope).ToList();
        var findings = new List<Finding>();
        var warnings = new List<AnalysisWarning>();

        if (ReadExclusions(context.FileSystem) is not { } exclusions)
        {
            // Liste var ama okunamıyor: kullanıcının korumak istediği dosyalar bilinmeden hiçbir şey önerilmez.
            warnings.Add(new AnalysisWarning(new LocalizedText(CleaningText.ExclusionsUnreadable), CleaningExclusions.FileIn(environment.User.LocalAppData)));
            return Task.FromResult(new AnalysisResult(AnalysisId.New(), Descriptor.Id, context.Clock.UtcNow, findings, warnings));
        }

        for (var i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            progress?.Report(new ActionProgress(i, targets.Count, target.Key));
            var authorization = new PathAuthorization(environment.PathPolicy, target.Roots);
            var files = FileScanner.Scan(context.FileSystem, target, authorization, context.Clock.UtcNow, ct);
            files.RemoveAll(f => exclusions.Contains(f.Path));
            if (files.Count == 0)
            {
                continue;
            }

            var blocking = FindBlockingProcess(target);
            if (blocking is not null)
            {
                warnings.Add(new AnalysisWarning(new LocalizedText(CleaningText.ProcessRunning, [blocking]), target.Key));
            }

            var id = new FindingId(target.Key);
            _scanned[id] = (target, files);
            findings.Add(new Finding(
                id,
                target.Title,
                target.Why,
                target.Risk,
                new BytesGain(files.Sum(static f => f.Length), Certainty.Estimated),
                [
                    .. target.Roots.Select(static r => new Evidence(EvidenceKind.DirectoryPath, r)),
                    new Evidence(EvidenceKind.Measurement, files.Count.ToString(CultureInfo.InvariantCulture), new LocalizedText(CleaningText.FileCount)),
                ],
                target.SelectedByDefault && blocking is null));
        }

        progress?.Report(new ActionProgress(targets.Count, targets.Count, null));
        return Task.FromResult(new AnalysisResult(AnalysisId.New(), Descriptor.Id, context.Clock.UtcNow, findings, warnings));
    }

    public Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(selection);
        var items = new List<PreviewItem>();
        var total = 0;
        foreach (var id in selection)
        {
            if (!_scanned.TryGetValue(id, out var scanned))
            {
                continue;
            }

            var operation = scanned.Target.Mode == CleanupMode.Delete ? PreviewOperation.DeleteFile : PreviewOperation.QuarantineFile;
            total += scanned.Files.Count;
            items.AddRange(scanned.Files
                .Take(Math.Max(0, PreviewResult.MaxListedItems - items.Count))
                .Select(f => new PreviewItem(id, operation, f.Path, scanned.Target.Risk)));
        }

        return Task.FromResult(new PreviewResult(analysis.Id, items, total, Descriptor.RequiresRestorePoint, Descriptor.RequiresReboot));
    }

    public async Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(journal);
        var selected = plan.SelectedFindings.Where(f => _scanned.ContainsKey(f.Id)).ToList();
        var total = selected.Sum(f => _scanned[f.Id].Files.Count);
        var done = 0;
        var outcomes = new List<ItemOutcome>();

        foreach (var finding in selected)
        {
            var (target, files) = _scanned[finding.Id];
            var target0 = target.Roots[0];
            var blocking = FindBlockingProcess(target);
            if (blocking is not null)
            {
                done += files.Count;
                outcomes.Add(new ItemOutcome(finding.Id, ItemStatus.Skipped, target0, new LocalizedText(CleaningText.ProcessRunning, [blocking])));
                continue;
            }

            var authorization = new PathAuthorization(environment.PathPolicy, target.Roots);
            var tally = new Tally();
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                if (++done % ProgressInterval == 0)
                {
                    progress?.Report(new ActionProgress(done, total, file.Path));
                }

                if (!IsUnchanged(file))
                {
                    tally.Changed++;
                    continue;
                }

                if (target.Mode == CleanupMode.Delete)
                {
                    await DeleteAsync(plan.Changeset, journal, file, authorization, tally, ct).ConfigureAwait(false);
                }
                else
                {
                    await QuarantineAsync(plan.Changeset, journal, file, authorization, tally, ct).ConfigureAwait(false);
                }
            }

            outcomes.Add(ToOutcome(finding.Id, target0, tally));
        }

        progress?.Report(new ActionProgress(total, total, null));
        return new ApplyResult(plan.Changeset, outcomes);
    }

    public Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(result);
        var mismatches = _removed
            .Where(path => environment.FileSystem.GetEntry(path) is not null)
            .Take(MaxVerifyMismatches)
            .Select(static path => new ItemOutcome(new FindingId("verify"), ItemStatus.Failed, path, new LocalizedText(CleaningText.StillPresent)))
            .ToList();
        return Task.FromResult(new VerifyResult(result.Changeset, mismatches.Count == 0, mismatches));
    }

    public Task<RollbackResult> RollbackAsync(ChangesetId changeset, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct) =>
        throw new NotSupportedException("File cleaning is rolled back by the engine's RollbackService from journal records.");

    private static ItemOutcome ToOutcome(FindingId id, string target, Tally tally)
    {
        var status = tally.Failed > 0 ? ItemStatus.Failed : tally.Removed > 0 ? ItemStatus.Applied : ItemStatus.Skipped;
        var message = new LocalizedText(
            CleaningText.ResultSummary,
            [
                tally.Removed.ToString(CultureInfo.InvariantCulture),
                tally.Quarantined.ToString(CultureInfo.InvariantCulture),
                tally.InUse.ToString(CultureInfo.InvariantCulture),
                tally.Changed.ToString(CultureInfo.InvariantCulture),
                tally.Failed.ToString(CultureInfo.InvariantCulture),
            ]);

        // Karantinaya taşınan baytlar henüz boşalmadı (TTL sonunda boşalır); dürüst raporlama için sayılmaz.
        return new ItemOutcome(id, status, target, message, tally.BytesFreed);
    }

    private async Task DeleteAsync(ChangesetId changeset, IChangeJournal journal, ScannedFile file, PathAuthorization authorization, Tally tally, CancellationToken ct)
    {
        await using var change = await journal.PrepareAsync(changeset, new FileDeleted(file.Path, file.Length), ct).ConfigureAwait(false);
        var result = environment.FileOps.DeleteFile(file.Path, authorization);
        if (result.Succeeded)
        {
            await change.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            _removed.Add(file.Path);
            tally.Removed++;
            tally.BytesFreed += file.Length;
        }
        else
        {
            await RecordFailureAsync(change, result, tally).ConfigureAwait(false);
        }
    }

    private async Task QuarantineAsync(ChangesetId changeset, IChangeJournal journal, ScannedFile file, PathAuthorization authorization, Tally tally, CancellationToken ct)
    {
        var planned = environment.Quarantine.Plan(changeset, file.Path, authorization);
        if (planned.Plan is not { } quarantinePlan)
        {
            Count(planned.Failure?.Status ?? FileOpStatus.Failed, tally);
            return;
        }

        await using var change = await journal.PrepareAsync(changeset, new FileQuarantined(file.Path, quarantinePlan.QuarantinePath, quarantinePlan.Size), ct).ConfigureAwait(false);
        var executed = await environment.Quarantine.ExecuteAsync(quarantinePlan, authorization, ct).ConfigureAwait(false);
        if (executed.Operation.Succeeded)
        {
            await change.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            _removed.Add(file.Path);
            tally.Quarantined++;
        }
        else
        {
            await RecordFailureAsync(change, executed.Operation, tally).ConfigureAwait(false);
        }
    }

    private static async Task RecordFailureAsync(IPreparedChange change, FileOpResult result, Tally tally)
    {
        Count(result.Status, tally);
        if (result.Status == FileOpStatus.Failed)
        {
            await change.FailAsync($"{result.Status} {result.Win32Error} {result.Detail}", CancellationToken.None).ConfigureAwait(false);
        }

        // Diğer durumlarda (kilitli, bulunamadı, politika reddi) değişiklik hiç uygulanmadı: dispose ile NotApplied olur.
    }

    private static void Count(FileOpStatus status, Tally tally)
    {
        switch (status)
        {
            case FileOpStatus.Locked or FileOpStatus.AccessDenied:
                tally.InUse++;
                break;
            case FileOpStatus.Failed:
                tally.Failed++;
                break;
            default:
                tally.Changed++;
                break;
        }
    }

    private bool IsUnchanged(ScannedFile file)
    {
        var current = environment.FileSystem.GetEntry(file.Path);
        return current is { IsDirectory: false, IsReparsePoint: false, IsCloudPlaceholder: false } &&
               current.Length == file.Length &&
               current.LastWriteTimeUtc == file.LastWriteTimeUtc;
    }

    private CleaningExclusions? ReadExclusions(IReadOnlyFileSystem fileSystem)
    {
        var file = CleaningExclusions.FileIn(environment.User.LocalAppData);
        return fileSystem.GetEntry(file) is null ? CleaningExclusions.None
            : fileSystem.ReadSmallTextFile(file, CleaningExclusions.MaxBytes) is { } text ? CleaningExclusions.Parse(text)
            : null;
    }

    private string? FindBlockingProcess(CleaningTarget target) =>
        target.BlockingProcesses.FirstOrDefault(environment.Processes.IsRunning);

    /// <summary>
    /// Kullanıcı kapsamındaki eylemler yalnızca çağıranın kendi AppData ağacında çalışır. Kullanıcının düzenleyebildiği
    /// yapılandırmalar (ör. Firefox profiles.ini'deki mutlak yol) başka bir kullanıcının dosyalarını hedef gösteremez.
    /// </summary>
    private bool IsWithinCallerScope(CleaningTarget target) =>
        Descriptor.Scope != ActionScope.CurrentUser ||
        target.Roots.All(root => IsUnder(root, environment.User.LocalAppData) || IsUnder(root, environment.User.RoamingAppData));

    private static bool IsUnder(string path, string parent)
    {
        var full = Path.GetFullPath(path);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent)) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Tally
    {
        public int Removed { get; set; }

        public int Quarantined { get; set; }

        public int InUse { get; set; }

        public int Changed { get; set; }

        public int Failed { get; set; }

        public long BytesFreed { get; set; }
    }
}
