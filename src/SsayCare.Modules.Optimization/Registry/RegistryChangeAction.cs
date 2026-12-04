using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;

namespace SsayCare.Modules.Optimization.Registry;

/// <param name="Before">Analizde okunan değer (<c>null</c> = yoktu). Apply anında farklıysa değişiklik atlanır.</param>
internal sealed record RegistryEdit(RegistryValuePath Path, RegistryValue? Before, RegistryValue After);

/// <summary>Bir bulgu ve onu gerçekleştiren registry değişiklikleri. Bulgunun tüm değişiklikleri birlikte uygulanır.</summary>
internal sealed record PlannedChange(Finding Finding, IReadOnlyList<RegistryEdit> Edits);

/// <summary>Bir registry eyleminin hedeflerini salt okuma bağlamından üretir. Hedefler kodda tanımlıdır (ADR-0018).</summary>
internal interface IRegistryPlanner
{
    IReadOnlyList<PlannedChange> Plan(AnalysisContext context, ActionEnvironment environment, ICollection<AnalysisWarning> warnings, CancellationToken ct);
}

/// <summary>
/// Registry değeri yazan eylemlerin ortak yaşam döngüsü. Her yazma, yazma politikasından geçer ve önce-değeriyle journal'a
/// girer; uygulama sırasında oluşturulan anahtarlar da kaydedilir. Geri alma Engine'in genel RollbackService'idir.
/// </summary>
internal sealed class RegistryChangeAction(ActionDescriptor descriptor, ActionEnvironment environment, IRegistryPlanner planner) : IMaintenanceAction
{
    private readonly Dictionary<FindingId, PlannedChange> _planned = [];
    private readonly List<RegistryEdit> _applied = [];
    private bool _analyzed;

    public ActionDescriptor Descriptor { get; } = descriptor;

    public Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_analyzed)
        {
            throw new InvalidOperationException("An action instance analyzes exactly once.");
        }

        _analyzed = true;
        var warnings = new List<AnalysisWarning>();
        var planned = planner.Plan(context, environment, warnings, ct);
        foreach (var change in planned)
        {
            EnsureWithinScope(change);
            _planned.Add(change.Finding.Id, change);
        }

        progress?.Report(new ActionProgress(1, 1, null));
        return Task.FromResult(new AnalysisResult(AnalysisId.New(), Descriptor.Id, context.Clock.UtcNow, planned.Select(static p => p.Finding).ToList(), warnings));
    }

    public Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(selection);
        var items = selection
            .Where(_planned.ContainsKey)
            .SelectMany(id => _planned[id].Edits.Select(e => new PreviewItem(id, PreviewOperation.SetRegistryValue, e.Path.ToString(), _planned[id].Finding.Risk)))
            .ToList();
        return Task.FromResult(new PreviewResult(analysis.Id, items, items.Count, Descriptor.RequiresRestorePoint, Descriptor.RequiresReboot));
    }

    public async Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(journal);
        var controls = environment.RequiredControls;
        var selected = plan.SelectedFindings.Where(f => _planned.ContainsKey(f.Id)).ToList();
        var outcomes = new List<ItemOutcome>();

        for (var i = 0; i < selected.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var change = _planned[selected[i].Id];
            var target = change.Edits[0].Path.ToString();
            progress?.Report(new ActionProgress(i, selected.Count, target));

            // Bulgunun tüm değişiklikleri önce denetlenir: biri reddedilirse ya da değişmişse hiçbiri yazılmaz.
            if (change.Edits.Select(e => controls.RegistryPolicy.Evaluate(e.Path.Key, e.Path.Name)).FirstOrDefault(static r => r is not null) is { } denied)
            {
                outcomes.Add(new ItemOutcome(change.Finding.Id, ItemStatus.Failed, target, new LocalizedText(OptimizationText.PolicyDenied, [denied])));
                continue;
            }

            if (change.Edits.Any(e => !Equals(controls.Registry.GetValue(e.Path), e.Before)))
            {
                outcomes.Add(new ItemOutcome(change.Finding.Id, ItemStatus.Skipped, target, new LocalizedText(OptimizationText.ChangedSinceAnalysis)));
                continue;
            }

            outcomes.Add(await ApplyChangeAsync(plan.Changeset, journal, change, ct).ConfigureAwait(false));
        }

        progress?.Report(new ActionProgress(selected.Count, selected.Count, null));
        return new ApplyResult(plan.Changeset, outcomes);
    }

    public Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(result);
        var registry = environment.RequiredControls.Registry;
        var mismatches = _applied
            .Where(e => !Equals(registry.GetValue(e.Path), e.After))
            .Select(static e => new ItemOutcome(new FindingId("verify"), ItemStatus.Failed, e.Path.ToString(), new LocalizedText(OptimizationText.NotPersisted)))
            .ToList();
        return Task.FromResult(new VerifyResult(result.Changeset, mismatches.Count == 0, mismatches));
    }

    public Task<RollbackResult> RollbackAsync(ChangesetId changeset, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct) =>
        throw new NotSupportedException("Registry changes are rolled back by the engine's RollbackService from journal records.");

    private async Task<ItemOutcome> ApplyChangeAsync(ChangesetId changeset, IChangeJournal journal, PlannedChange change, CancellationToken ct)
    {
        var controls = environment.RequiredControls;
        foreach (var edit in change.Edits)
        {
            try
            {
                if (TopmostMissingKey(edit.Path.Key) is { } created)
                {
                    if (controls.RegistryPolicy.Evaluate(created, null) is { } denied)
                    {
                        return new ItemOutcome(change.Finding.Id, ItemStatus.Failed, edit.Path.ToString(), new LocalizedText(OptimizationText.PolicyDenied, [denied]));
                    }

                    await using var keyChange = await journal.PrepareAsync(changeset, new RegistryKeyCreated(created), ct).ConfigureAwait(false);
                    controls.Registry.CreateKey(edit.Path.Key);
                    await keyChange.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                }

                await using var valueChange = await journal.PrepareAsync(changeset, new RegistryValueSet(edit.Path, edit.Before, edit.After), ct).ConfigureAwait(false);
                try
                {
                    controls.Registry.SetValue(edit.Path, edit.After);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await valueChange.FailAsync(ex.Message, CancellationToken.None).ConfigureAwait(false);
                    return new ItemOutcome(change.Finding.Id, ItemStatus.Failed, edit.Path.ToString(), new LocalizedText(OptimizationText.WriteFailed, [ex.Message]));
                }

                await valueChange.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                _applied.Add(edit);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new ItemOutcome(change.Finding.Id, ItemStatus.Failed, edit.Path.ToString(), new LocalizedText(OptimizationText.WriteFailed, [ex.Message]));
            }
        }

        return new ItemOutcome(change.Finding.Id, ItemStatus.Applied, change.Edits[0].Path.ToString());
    }

    private RegistryKeyPath? TopmostMissingKey(RegistryKeyPath key)
    {
        var registry = environment.RequiredControls.Registry;
        RegistryKeyPath? missing = null;
        var current = key;
        while (!registry.KeyExists(current))
        {
            missing = current;
            var parent = current.SubKey.LastIndexOf('\\');
            if (parent < 0)
            {
                break;
            }

            current = new RegistryKeyPath(current.Root, current.SubKey[..parent]);
        }

        return missing;
    }

    /// <summary>Kullanıcı kapsamlı eylem yalnızca çağıranın hive'ına, makine eylemi yalnızca HKLM'ye yazar (ADR-0011).</summary>
    private void EnsureWithinScope(PlannedChange change)
    {
        var expected = Descriptor.Scope == ActionScope.CurrentUser ? RegistryRoot.CurrentUser : RegistryRoot.LocalMachine;
        if (change.Edits.Count == 0 || change.Edits.Any(e => e.Path.Key.Root != expected))
        {
            throw new InvalidOperationException($"{Descriptor.Id}: finding '{change.Finding.Id}' writes outside the action's scope.");
        }
    }
}
