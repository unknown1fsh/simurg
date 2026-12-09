using System.Security.Cryptography;
using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Actions.Registry;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;

namespace SsayCare.Modules.Toolbox.RegistryCleaning;

internal sealed class RegistryOrphanProvider(string id, ActionScope scope) : IActionProvider
{
    public ActionDescriptor Descriptor { get; } = new(
        new ActionId(id),
        ActionCategory.Toolbox,
        new LocalizedText(ToolboxText.Title(id)),
        new LocalizedText(ToolboxText.Description(id)),
        RiskLevel.Moderate,
        Reversibility.FullyReversible,
        scope,
        requiresReboot: false,
        requiresRestorePoint: true,
        OsRequirement.Windows10V22H2OrLater);

    public IMaintenanceAction Create(ActionEnvironment environment) => new RegistryOrphanAction(Descriptor, environment);
}

/// <summary>
/// Yetim registry kayıtlarını siler (ADR-0024 §2). Hiçbir bulgu ön seçili değildir. Anahtar silinmeden önce anlık görüntü ve
/// <c>.reg</c> olarak, değer ise önce-değeriyle journal'a yedeklenir; geri alma Engine'in RollbackService'idir.
/// </summary>
internal sealed class RegistryOrphanAction(ActionDescriptor descriptor, ActionEnvironment environment) : IMaintenanceAction
{
    private readonly Dictionary<FindingId, RegistryOrphan> _planned = [];

    public ActionDescriptor Descriptor { get; } = descriptor;

    public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        _planned.Clear();
        var findings = new List<Finding>();
        foreach (var orphan in RegistryOrphanScanner.Find(Descriptor.Scope, context, environment.User, environment.System, ct))
        {
            var id = new FindingId("orphan:" + Hash(orphan.Location));
            if (!_planned.TryAdd(id, orphan))
            {
                continue;
            }

            findings.Add(new Finding(
                id,
                new LocalizedText(ToolboxText.OrphanFinding(orphan.Kind), [orphan.Name]),
                new LocalizedText(ToolboxText.OrphanWhy, [orphan.MissingFile]),
                RiskLevel.Moderate,
                new NoGain(),
                [
                    new Evidence(orphan.ValueName is null ? EvidenceKind.RegistryKey : EvidenceKind.RegistryValue, orphan.Location),
                    new Evidence(EvidenceKind.FilePath, orphan.MissingFile),
                ],
                selectedByDefault: false));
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
                _planned[id].ValueName is null ? PreviewOperation.DeleteRegistryKey : PreviewOperation.DeleteRegistryValue,
                _planned[id].Location,
                RiskLevel.Moderate))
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
            var orphan = _planned[selected[i].Id];
            progress?.Report(new ActionProgress(i, selected.Count, orphan.Location));
            outcomes.Add(await DeleteAsync(selected[i].Id, orphan, plan.Changeset, journal, ct).ConfigureAwait(false));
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
        throw new NotSupportedException("Registry cleaning is rolled back by the engine's RollbackService from journal records.");

    private async Task<ItemOutcome> DeleteAsync(FindingId id, RegistryOrphan orphan, ChangesetId changeset, IChangeJournal journal, CancellationToken ct)
    {
        var controls = environment.RequiredControls;
        if (controls.RegistryPolicy.Evaluate(orphan.Key, orphan.ValueName) is { } reason)
        {
            return new ItemOutcome(id, ItemStatus.Skipped, orphan.Location, new LocalizedText(RegistryActionText.PolicyDenied, [reason]));
        }

        // Program analizden sonra yeniden kurulmuş olabilir.
        if (!RegistryOrphanScanner.IsCertainlyMissing(environment.FileSystem, orphan.MissingFile, environment.System))
        {
            return new ItemOutcome(id, ItemStatus.Skipped, orphan.Location, new LocalizedText(RegistryActionText.ChangedSinceAnalysis));
        }

        try
        {
            return orphan.ValueName is { } name
                ? await DeleteValueAsync(new RegistryValuePath(orphan.Key, name)).ConfigureAwait(false)
                : await DeleteKeyAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ItemOutcome(id, ItemStatus.Failed, orphan.Location, new LocalizedText(RegistryActionText.WriteFailed, [ex.Message]));
        }

        async Task<ItemOutcome> DeleteValueAsync(RegistryValuePath path)
        {
            if (controls.Registry.GetValue(path) is not { } before)
            {
                return new ItemOutcome(id, ItemStatus.Skipped, orphan.Location);
            }

            var change = await journal.PrepareAsync(changeset, new RegistryValueDeleted(path, before), ct).ConfigureAwait(false);
            await using (change.ConfigureAwait(false))
            {
                controls.Registry.DeleteValue(path);
                await change.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            }

            return new ItemOutcome(id, ItemStatus.Applied, orphan.Location);
        }

        async Task<ItemOutcome> DeleteKeyAsync()
        {
            if (!controls.Registry.KeyExists(orphan.Key))
            {
                return new ItemOutcome(id, ItemStatus.Skipped, orphan.Location);
            }

            var (snapshot, audit) = await controls.RequiredKeyBackup.BackupAsync(changeset, orphan.Key, ct).ConfigureAwait(false);
            var change = await journal.PrepareAsync(changeset, new RegistryKeyDeleted(orphan.Key, snapshot, audit), ct).ConfigureAwait(false);
            await using (change.ConfigureAwait(false))
            {
                controls.Registry.DeleteKeyTree(orphan.Key);
                await change.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            }

            return new ItemOutcome(id, ItemStatus.Applied, orphan.Location);
        }
    }

    private static string Hash(string location) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(location.ToUpperInvariant())))[..16];
}
