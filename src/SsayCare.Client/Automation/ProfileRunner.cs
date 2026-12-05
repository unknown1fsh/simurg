using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Primitives;
using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;
using SsayCare.Rules;

namespace SsayCare.Client.Automation;

public enum ProfileItemOutcome
{
    Applied,
    NothingFound,

    /// <summary>Bulgu var ama hiçbiri varsayılan seçili değil, ya da eylem Low üstü / geri yükleme noktası / onay istiyor.</summary>
    NeedsReview,
    Unsupported,
    NeedsAdministrator,
    Failed,
}

/// <param name="Findings">Gözden geçirilecek bulgu sayısı; analiz edilmediyse null.</param>
public sealed record ProfileRunItem(
    ActionId Action,
    ProfileItemOutcome Outcome,
    long BytesFreed = 0,
    ChangesetId? Changeset = null,
    int? Findings = null,
    int FailedItems = 0,
    string? ErrorCode = null);

public sealed record ProfileRunResult(string ProfileId, IReadOnlyList<ProfileRunItem> Items)
{
    public long BytesFreed => Items.Sum(static i => i.BytesFreed);

    public bool HasFailures => Items.Any(static i => i.Outcome == ProfileItemOutcome.Failed || i.FailedItems > 0);
}

/// <summary>
/// Profili çalıştırır (ADR-0021 §5): normal Analiz → Uygula akışı, yalnızca <b>varsayılan seçimler</b> ve yalnızca risk
/// seviyesi Low ve altı, geri yükleme noktası ya da geri alınamaz onayı istemeyen eylemler. Geri kalan her şey
/// "gözden geçir" olarak raporlanır; profil hiçbir onayı kullanıcı adına vermez. Engine her adımı ayrıca denetler.
/// </summary>
public sealed class ProfileRunner(IEngineGateway engine)
{
    public async Task<ProfileRunResult> RunAsync(MaintenanceProfile profile, IProgress<ActionProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var catalog = (await engine.SendAsync<CatalogResult>(new GetCatalogCommand(), null, ct).ConfigureAwait(false)).Actions
            .ToDictionary(static d => d.Id);
        var isAdministrator = engine.Session?.IsAdministrator ?? false;
        var items = new List<ProfileRunItem>();
        foreach (var id in profile.Actions)
        {
            if (!catalog.TryGetValue(id, out var descriptor))
            {
                items.Add(new ProfileRunItem(id, ProfileItemOutcome.Unsupported));
                continue;
            }

            if (descriptor.Scope == ActionScope.Machine && !isAdministrator)
            {
                items.Add(new ProfileRunItem(id, ProfileItemOutcome.NeedsAdministrator));
                continue;
            }

            if (!CanApplyUnattended(descriptor))
            {
                items.Add(new ProfileRunItem(id, ProfileItemOutcome.NeedsReview));
                continue;
            }

            try
            {
                items.Add(await RunActionAsync(descriptor, progress, ct).ConfigureAwait(false));
            }
            catch (EngineCommandException ex)
            {
                items.Add(new ProfileRunItem(id, ProfileItemOutcome.Failed, ErrorCode: ex.Code));
            }
        }

        return new ProfileRunResult(profile.Id, items);
    }

    public static bool CanApplyUnattended(ActionDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        return descriptor.Risk <= RiskLevel.Low
               && !descriptor.RequiresRestorePoint
               && !descriptor.RequiresReboot
               && !(descriptor.Reversibility == Reversibility.Irreversible && descriptor.Risk > RiskLevel.Safe);
    }

    private async Task<ProfileRunItem> RunActionAsync(ActionDescriptor descriptor, IProgress<ActionProgress>? progress, CancellationToken ct)
    {
        var analysis = (await engine.SendAsync<AnalyzeResult>(new AnalyzeCommand(descriptor.Id, new AnalyzeOptions()), progress, ct).ConfigureAwait(false)).Analysis;
        var selection = analysis.Findings.Where(static f => f.SelectedByDefault && f.Risk <= RiskLevel.Low).Select(static f => f.Id).ToList();
        if (selection.Count == 0)
        {
            return analysis.Findings.Count == 0
                ? new ProfileRunItem(descriptor.Id, ProfileItemOutcome.NothingFound)
                : new ProfileRunItem(descriptor.Id, ProfileItemOutcome.NeedsReview, Findings: analysis.Findings.Count);
        }

        var applied = (await engine.SendAsync<ApplyCommandResult>(new ApplyCommand(analysis.Id, selection, new ApplyOptions()), progress, ct).ConfigureAwait(false)).Result;
        var remaining = analysis.Findings.Count - selection.Count;
        return new ProfileRunItem(
            descriptor.Id,
            ProfileItemOutcome.Applied,
            applied.TotalBytesFreed,
            applied.Changeset,
            remaining > 0 ? remaining : null,
            applied.Items.Count(static i => i.Status == ItemStatus.Failed));
    }
}
