using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Client.FloatingButton;

/// <summary>
/// Halka rengi bir skor değil, ölçülen durumdur (açıklanabilir skor Faz 5'te): Engine yoksa gri,
/// Sistem Koruması kapalı ya da yarıda kalmış işlem varsa sarı, aksi hâlde yeşil.
/// </summary>
public enum HealthRing
{
    Unknown,
    Good,
    Attention,
}

public static class HealthProbe
{
    /// <summary>Hata yutulmaz ama butonu düşürmez: Engine'e ulaşılamazsa durum "bilinmiyor" olur.</summary>
    public static async Task<HealthRing> ProbeAsync(IEngineGateway engine, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(engine);
        try
        {
            var status = await engine.SendAsync<EngineStatusResult>(new GetEngineStatusCommand(), null, ct);
            var restore = (await engine.SendAsync<RestorePointStatusResult>(new GetRestorePointStatusCommand(), null, ct)).Status;
            return status.InterruptedChangesets > 0 || !restore.ProtectionEnabled ? HealthRing.Attention : HealthRing.Good;
        }
        catch (Exception ex) when (ex is EngineCommandException or IOException or OperationCanceledException)
        {
            return HealthRing.Unknown;
        }
    }
}
