using SsayCare.Core.Actions;
using SsayCare.Core.Health;
using SsayCare.Core.Inventory;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;
using SsayCare.Core.Safety;
using SsayCare.Engine.Execution;
using SsayCare.Engine.Ipc;

namespace SsayCare.Engine.Commands;

/// <summary>Skora giren salt okuma raporları (docs/SCORING.md).</summary>
internal sealed record HealthPolicy(IReadOnlyList<ActionId> Reports)
{
    public static HealthPolicy Default { get; } = new([new ActionId("security.status"), new ActionId("updates.status")]);
}

/// <summary>
/// Sağlık skoru ve ölçüm geçmişi (ADR-0021 §3-4). Hiçbir şey değiştirmez; yalnızca kendi ölçüm veritabanına yazar.
/// Örnek en fazla saatte bir kaydedilir ve 90 günden eskiler silinir.
/// </summary>
internal sealed class HealthService(
    HealthPolicy policy,
    IReportCatalog reports,
    ICallerScopedFactory scoped,
    IRestorePointService restorePoints,
    IMetricsProbe probe,
    IMetricsStore store,
    IClock clock)
{
    public static readonly TimeSpan SampleInterval = TimeSpan.FromHours(1);
    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);
    public const int MaxHistoryDays = 90;

    public async Task<(HealthScore Score, MetricSample Sample)> ComputeAsync(
        CallerContext caller, int interruptedChangesets, long? safeReclaimableBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var environment = scoped.CreateReportEnvironment(caller);
        var generated = new List<Report>();
        var failed = new List<LocalizedText>();
        foreach (var id in policy.Reports)
        {
            if (reports.Find(id) is not { } provider)
            {
                continue;
            }

            try
            {
                generated.Add(await ScopeExecutor.RunAnalysisAsync(provider.Descriptor.Scope, caller, () => provider.GenerateAsync(environment, ct)).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Rapor üretilemezse ceza yok: "bilinmiyor" olarak listelenir.
                failed.Add(provider.Descriptor.Title);
            }
        }

        bool? protection;
        try
        {
            protection = (await restorePoints.GetStatusAsync(ct).ConfigureAwait(false)).ProtectionEnabled;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            protection = null;
        }

        var now = clock.UtcNow;
        var score = HealthScoring.Score(generated, new HealthFacts(protection, interruptedChangesets, safeReclaimableBytes), now);
        if (failed.Count > 0)
        {
            score = score with { Unknown = [.. score.Unknown, .. failed] };
        }

        var sample = new MetricSample(
            now,
            probe.SystemDriveFreeBytes(),
            CountStartupItems(environment),
            probe.LastBootMs(),
            probe.ProcessCount(),
            probe.CommittedBytes(),
            score.Value);
        await RecordAsync(caller.Identity.Sid, sample, ct).ConfigureAwait(false);
        return (score, sample);
    }

    public Task<IReadOnlyList<MetricSample>> HistoryAsync(CallerContext caller, int days, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var from = clock.UtcNow - TimeSpan.FromDays(Math.Clamp(days, 1, MaxHistoryDays));
        return store.ListAsync(caller.Identity.Sid, from, ct);
    }

    private async Task RecordAsync(string sid, MetricSample sample, CancellationToken ct)
    {
        var latest = await store.LatestAsync(sid, ct).ConfigureAwait(false);
        if (latest is not null && sample.At - latest.At < SampleInterval)
        {
            return;
        }

        await store.RecordAsync(sid, sample, ct).ConfigureAwait(false);
        await store.PruneAsync(sample.At - Retention, ct).ConfigureAwait(false);
    }

    /// <summary>Çağıranın ve makinenin etkin (devre dışı bırakılmamış) Run/Başlangıç klasörü öğeleri.</summary>
    private static int? CountStartupItems(ReportEnvironment environment)
    {
        try
        {
            var registry = environment.Context.Registry;
            var fileSystem = environment.Context.FileSystem;
            return StartupInventory.Read(registry, fileSystem, ActionScope.CurrentUser, environment.User, environment.System).Count(static e => !e.IsDisabled)
                   + StartupInventory.Read(registry, fileSystem, ActionScope.Machine, environment.User, environment.System).Count(static e => !e.IsDisabled);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
