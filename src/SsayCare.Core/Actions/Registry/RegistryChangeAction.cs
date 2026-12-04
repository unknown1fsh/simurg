using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;

namespace SsayCare.Core.Actions.Registry;

/// <param name="Before">Analizde okunan değer (<c>null</c> = yoktu). Apply anında farklıysa değişiklik atlanır.</param>
/// <param name="After">Yazılacak değer; <c>null</c> değerin silinmesi demektir (<see cref="RegistryValueDeleted"/>).</param>
public sealed record RegistryEdit(RegistryValuePath Path, RegistryValue? Before, RegistryValue? After)
{
    public bool IsDelete => After is null;
}

/// <summary>Bir bulgu ve onu gerçekleştiren registry değişiklikleri. Bulgunun tüm değişiklikleri birlikte uygulanır.</summary>
public sealed record PlannedChange(Finding Finding, IReadOnlyList<RegistryEdit> Edits);

/// <summary>Bir registry eyleminin hedeflerini salt okuma bağlamından üretir. Hedefler kodda tanımlıdır (ADR-0018).</summary>
public interface IRegistryPlanner
{
    IReadOnlyList<PlannedChange> Plan(AnalysisContext context, ActionEnvironment environment, ICollection<AnalysisWarning> warnings, CancellationToken ct);
}

/// <summary>Registry eylemlerinin ortak sonuç metinleri (.resx anahtarları).</summary>
public static class RegistryActionText
{
    public const string PolicyDenied = "action.result.policy-denied";
    public const string ChangedSinceAnalysis = "action.result.changed";
    public const string WriteFailed = "action.result.write-failed";
    public const string NotPersisted = "action.verify.not-persisted";
}

/// <summary>
/// Registry değeri yazan ya da silen eylemlerin ortak yaşam döngüsü. Her değişiklik yazma politikasından geçer ve
/// önce-değeriyle journal'a girer; uygulama sırasında oluşturulan anahtarlar da kaydedilir. Geri alma Engine'in genel
/// RollbackService'idir.
/// </summary>
public sealed class RegistryChangeAction(ActionDescriptor descriptor, ActionEnvironment environment, IRegistryPlanner planner) : IMaintenanceAction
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
            EnsureWellFormed(change);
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
            .SelectMany(id => _planned[id].Edits.Select(e => new PreviewItem(
                id,
                e.IsDelete ? PreviewOperation.DeleteRegistryValue : PreviewOperation.SetRegistryValue,
                e.Path.ToString(),
                _planned[id].Finding.Risk)))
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
                outcomes.Add(new ItemOutcome(change.Finding.Id, ItemStatus.Failed, target, new LocalizedText(RegistryActionText.PolicyDenied, [denied])));
                continue;
            }

            if (change.Edits.Any(e => !Equals(controls.Registry.GetValue(e.Path), e.Before)))
            {
                outcomes.Add(new ItemOutcome(change.Finding.Id, ItemStatus.Skipped, target, new LocalizedText(RegistryActionText.ChangedSinceAnalysis)));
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
            .Select(static e => new ItemOutcome(new FindingId("verify"), ItemStatus.Failed, e.Path.ToString(), new LocalizedText(RegistryActionText.NotPersisted)))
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
                var failure = edit.After is { } after
                    ? await SetAsync(changeset, journal, edit, after, ct).ConfigureAwait(false)
                    : await DeleteAsync(changeset, journal, edit, ct).ConfigureAwait(false);
                if (failure is not null)
                {
                    return new ItemOutcome(change.Finding.Id, ItemStatus.Failed, edit.Path.ToString(), failure);
                }

                _applied.Add(edit);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new ItemOutcome(change.Finding.Id, ItemStatus.Failed, edit.Path.ToString(), new LocalizedText(RegistryActionText.WriteFailed, [ex.Message]));
            }
        }

        return new ItemOutcome(change.Finding.Id, ItemStatus.Applied, change.Edits[0].Path.ToString());

        async Task<LocalizedText?> SetAsync(ChangesetId id, IChangeJournal j, RegistryEdit edit, RegistryValue after, CancellationToken token)
        {
            if (TopmostMissingKey(edit.Path.Key) is { } created)
            {
                // Anahtar oluşturmak alt ağaçtaki hiçbir değeri etkilemez: alt ağaç (silme) kuralı değil, anahtarın kendi
                // konumu denetlenir. Geri alma da yalnızca altında hiç değer kalmamışsa siler (ChangeReverter).
                if (controls.RegistryPolicy.Evaluate(created, string.Empty) is { } denied)
                {
                    return new LocalizedText(RegistryActionText.PolicyDenied, [denied]);
                }

                var keyChange = await j.PrepareAsync(id, new RegistryKeyCreated(created), token).ConfigureAwait(false);
                await using (keyChange.ConfigureAwait(false))
                {
                    controls.Registry.CreateKey(edit.Path.Key);
                    await keyChange.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }

            var valueChange = await j.PrepareAsync(id, new RegistryValueSet(edit.Path, edit.Before, after), token).ConfigureAwait(false);
            await using (valueChange.ConfigureAwait(false))
            {
                return await RunAsync(valueChange, () => controls.Registry.SetValue(edit.Path, after)).ConfigureAwait(false);
            }
        }

        async Task<LocalizedText?> DeleteAsync(ChangesetId id, IChangeJournal j, RegistryEdit edit, CancellationToken token)
        {
            // Planlayıcı yalnızca var olan değerin silinmesini planlar; Before analizde okunan değerdir ve az önce yeniden doğrulandı.
            var before = edit.Before ?? throw new InvalidOperationException($"{Descriptor.Id}: delete of a missing value '{edit.Path}'.");
            var valueChange = await j.PrepareAsync(id, new RegistryValueDeleted(edit.Path, before), token).ConfigureAwait(false);
            await using (valueChange.ConfigureAwait(false))
            {
                return await RunAsync(valueChange, () => controls.Registry.DeleteValue(edit.Path)).ConfigureAwait(false);
            }
        }
    }

    private static async Task<LocalizedText?> RunAsync(IPreparedChange prepared, Action write)
    {
        try
        {
            write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await prepared.FailAsync(ex.Message, CancellationToken.None).ConfigureAwait(false);
            return new LocalizedText(RegistryActionText.WriteFailed, [ex.Message]);
        }

        await prepared.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return null;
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

    /// <summary>
    /// Kullanıcı kapsamlı eylem yalnızca çağıranın hive'ına, makine eylemi yalnızca HKLM'ye yazar (ADR-0011). Silme yalnızca
    /// analizde var olan bir değer için planlanabilir.
    /// </summary>
    private void EnsureWellFormed(PlannedChange change)
    {
        var expected = Descriptor.Scope == ActionScope.CurrentUser ? RegistryRoot.CurrentUser : RegistryRoot.LocalMachine;
        if (change.Edits.Count == 0 || change.Edits.Any(e => e.Path.Key.Root != expected))
        {
            throw new InvalidOperationException($"{Descriptor.Id}: finding '{change.Finding.Id}' writes outside the action's scope.");
        }

        if (change.Edits.Any(static e => e.IsDelete && e.Before is null))
        {
            throw new InvalidOperationException($"{Descriptor.Id}: finding '{change.Finding.Id}' deletes a value that does not exist.");
        }
    }
}
