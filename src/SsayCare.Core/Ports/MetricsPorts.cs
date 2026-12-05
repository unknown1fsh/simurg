namespace SsayCare.Core.Ports;

/// <summary>
/// Bir ölçüm anı (ADR-0021 §4). Ölçülemeyen alan <c>null</c>'dır; tahmin ya da varsayılan değer yazılmaz.
/// </summary>
/// <param name="LastBootMs">Son açılış süresi (Event ID 100, <c>BootTime</c>).</param>
public sealed record MetricSample(
    DateTimeOffset At,
    long? SystemDriveFreeBytes,
    int? StartupItems,
    int? LastBootMs,
    int? ProcessCount,
    long? CommittedBytes,
    int? HealthScore);

/// <summary>Sistem genelindeki ölçümler (Engine, SYSTEM). Başlangıç öğesi ve skor çağırana göre ayrıca doldurulur.</summary>
public interface IMetricsProbe
{
    long? SystemDriveFreeBytes();

    int? LastBootMs();

    int? ProcessCount();

    long? CommittedBytes();
}

/// <summary>Örnekler kullanıcıya (SID) bağlıdır: başlangıç öğeleri ve skor kullanıcıya özgüdür; başkasının geçmişi görünmez.</summary>
public interface IMetricsStore
{
    Task RecordAsync(string sid, MetricSample sample, CancellationToken ct);

    Task<MetricSample?> LatestAsync(string sid, CancellationToken ct);

    Task<IReadOnlyList<MetricSample>> ListAsync(string sid, DateTimeOffset from, CancellationToken ct);

    /// <summary>Saklama süresi dışındaki örnekleri siler; silinen sayıyı döndürür.</summary>
    Task<int> PruneAsync(DateTimeOffset before, CancellationToken ct);
}
