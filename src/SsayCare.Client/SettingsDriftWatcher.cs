using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.Client;

/// <summary>
/// Uygulanmış gizlilik/ayar değerlerinin geri çevrilip çevrilmediğini Engine'e sorar ve yalnızca sapma kümesi
/// değiştiğinde bildirir (ADR-0019 §7). Hiçbir ayarı yeniden uygulamaz; kullanıcı ilgili sayfadan karar verir.
/// </summary>
public sealed class SettingsDriftWatcher(IEngineGateway engine, IUserNotifier notifier)
{
    public static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    private string _lastNotified = string.Empty;

    /// <returns>Sapma sayısı; Engine'e ulaşılamazsa <c>null</c> (sessizce bir sonraki denemeye bırakılır).</returns>
    public async Task<int?> CheckAsync(CancellationToken ct)
    {
        SettingsDriftResult result;
        try
        {
            result = await engine.SendAsync<SettingsDriftResult>(new GetSettingsDriftCommand(), null, ct);
        }
        catch (EngineCommandException)
        {
            return null;
        }

        var signature = string.Join('\n', result.Items.Select(static i => i.Target + "=" + i.Current).Order(StringComparer.Ordinal));
        if (result.Items.Count > 0 && signature != _lastNotified)
        {
            notifier.Notify(Loc.Format("drift.notification", result.Items.Count));
        }

        _lastNotified = signature;
        return result.Items.Count;
    }
}
