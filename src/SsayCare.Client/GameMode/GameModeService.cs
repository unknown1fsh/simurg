using System.ComponentModel;
using SsayCare.Client.Settings;
using SsayCare.Localization;

namespace SsayCare.Client.GameMode;

public enum GameModeResult
{
    Enabled,
    EnabledOnBattery,
    Disabled,

    /// <summary>Yüksek/Nihai performans planı yok (Modern Standby cihazlarda Windows yalnızca Dengeli sunar).</summary>
    Unavailable,

    /// <summary>Önceki plan artık yok ya da geri yüklenemedi; kullanıcı Windows ayarlarından seçmeli.</summary>
    RestoreFailed,
}

/// <summary>
/// Oyun Modu (ADR-0018, bu fazda yalnızca güç planı): açılınca performans planına geçer, önceki plan ayarlara yazılır;
/// kapatınca, tray çıkınca ya da çökme sonrası ilk açılışta önceki plan geri yüklenir. Kalıcı sistem değişikliği yoktur.
/// </summary>
public sealed class GameModeService(ISettingsStore settings, IPowerSchemes power, IUserNotifier? notifier = null) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsActive => settings.Current.GameMode.Active;

    public GameModeResult Toggle() => IsActive ? Deactivate() : Activate();

    public GameModeResult Activate()
    {
        if (IsActive)
        {
            return GameModeResult.Enabled;
        }

        var target = power.Exists(KnownPowerSchemes.UltimatePerformance) ? KnownPowerSchemes.UltimatePerformance
            : power.Exists(KnownPowerSchemes.HighPerformance) ? KnownPowerSchemes.HighPerformance
            : (Guid?)null;
        var previous = power.GetActive();
        if (target is not { } scheme || previous is null || !power.SetActive(scheme))
        {
            return Report(GameModeResult.Unavailable);
        }

        // Önce durum yazılır: süreç bu noktadan sonra çökse de açılışta önceki plan geri gelir.
        settings.Update(s => s with { GameMode = new GameModeSettings { Active = true, PreviousScheme = previous } });
        OnChanged();
        return Report(power.IsOnBattery() ? GameModeResult.EnabledOnBattery : GameModeResult.Enabled);
    }

    public GameModeResult Deactivate()
    {
        var state = settings.Current.GameMode;
        if (!state.Active)
        {
            return GameModeResult.Disabled;
        }

        var restored = state.PreviousScheme is { } previous && power.Exists(previous) && power.SetActive(previous);
        settings.Update(s => s with { GameMode = new GameModeSettings() });
        OnChanged();
        return Report(restored ? GameModeResult.Disabled : GameModeResult.RestoreFailed);
    }

    /// <summary>Tray açılışında: önceki oturum Oyun Modu açıkken bittiyse (çökme, kapatma) planı geri yükler.</summary>
    public void RecoverAfterUnexpectedExit()
    {
        if (IsActive)
        {
            Deactivate();
        }
    }

    private GameModeResult Report(GameModeResult result)
    {
        notifier?.Notify(Loc.Get("gamemode." + result switch
        {
            GameModeResult.Enabled => "enabled",
            GameModeResult.EnabledOnBattery => "enabled-battery",
            GameModeResult.Disabled => "disabled",
            GameModeResult.Unavailable => "unavailable",
            _ => "restore-failed",
        }));
        return result;
    }

    private void OnChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
}
