using SsayCare.Client;
using SsayCare.Client.GameMode;
using SsayCare.Client.Monitoring;
using SsayCare.Client.Settings;
using SsayCare.Localization;
using SsayCare.Tray.FloatingButton;

namespace SsayCare.Tray;

/// <summary>
/// Tray sürecinin kompozisyon kökü (ADR-0017). Ana pencere ayrı süreçtir: açık değilse başlatılır, açıksa adlandırılmış olayla
/// öne getirilir. Çıkış her iki süreci de kapatır.
/// </summary>
internal sealed class TrayContext : ApplicationContext
{
    private readonly SettingsStore _settings;
    private readonly EngineGateway _engine;
    private readonly TrayIcon _tray;
    private readonly FabWindow _fab;
    private readonly GameModeService _gameMode;
    private readonly SettingsDriftWatcher _drift;
    private readonly System.Windows.Forms.Timer _driftTimer = new() { Interval = (int)SettingsDriftWatcher.FirstCheckDelay.TotalMilliseconds };

    // Kaynak uyarısı (ADR-0021 §8): yalnızca açıkken 30 sn'de bir; kapalıyken zamanlayıcı da durur.
    private readonly System.Windows.Forms.Timer _hogTimer = new() { Interval = 30_000 };
    private readonly ProcessSampler _processes = new();
    private readonly ResourceHogDetector _hogs = new();

    // Değişiklik koruması (ADR-0024 §6): yalnızca açıkken dakikada bir, salt okuma.
    private readonly System.Windows.Forms.Timer _guardTimer = new() { Interval = 60_000 };
    private readonly ChangeGuard _guard = ChangeGuard.ForThisUser();
    private string _language;
    private bool _exiting;

    public TrayContext(SettingsStore settings)
    {
        _settings = settings;
        _language = settings.Current.Language;
        _engine = new EngineGateway();
        QuickCleanService? quickClean = null;
        _tray = new TrayIcon(settings, new TrayActions(OpenMain, () => quickClean!.RunAsync(), () => _gameMode, Exit));
        quickClean = new QuickCleanService(_engine, _tray);
        _gameMode = new GameModeService(settings, new WindowsPowerSchemes(), _tray);
        _gameMode.RecoverAfterUnexpectedExit();
        _fab = new FabWindow(settings, _engine, quickClean, _gameMode, new SystemSnapshot(), _tray, new FabActions(OpenMain, OpenSettings));

        _drift = new SettingsDriftWatcher(_engine, _tray);
        _driftTimer.Tick += OnDriftTimer;
        _driftTimer.Start();

        _hogTimer.Tick += OnHogTimer;
        _hogTimer.Enabled = settings.Current.ResourceAlerts.Enabled;

        _guardTimer.Tick += OnGuardTimer;
        EnableGuard(settings.Current.ChangeGuard);

        settings.WatchForExternalChanges();
        settings.Changed += OnSettingsChanged;
        _fab.UpdateVisibility();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _settings.Changed -= OnSettingsChanged;
            _driftTimer.Dispose();
            _hogTimer.Dispose();
            _guardTimer.Dispose();
            _fab.Dispose();
            _tray.Dispose();
        }

        base.Dispose(disposing);
    }

    private void OpenMain() => Launch(UiProcesses.ShowMainSignal, null);

    private void OpenSettings() => Launch(UiProcesses.ShowSettingsSignal, UiProcesses.SettingsArgument);

    private void Launch(string signal, string? arguments)
    {
        if (!UiProcesses.TrySignal(signal) && !UiProcesses.TryStart(UiProcesses.AppExecutable, arguments))
        {
            _tray.Notify(Loc.Get("tray.app-unavailable"));
        }
    }

    private async void Exit()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _gameMode.Deactivate();
        UiProcesses.TrySignal(UiProcesses.ExitSignal);
        _fab.Close();
        _tray.Dispose();
        await _engine.DisposeAsync();
        ExitThread();
    }

    /// <summary>İlk kontrol açılıştan birkaç dakika sonra (açılışı yavaşlatmamak için), sonra 6 saatte bir.</summary>
    private async void OnDriftTimer(object? sender, EventArgs e)
    {
        _driftTimer.Interval = (int)SettingsDriftWatcher.Interval.TotalMilliseconds;
        try
        {
            await _drift.CheckAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Arka plan denetimi tray'i asla düşürmez; bir sonraki tetiklemede yeniden denenir.
        }
    }

    private void OnHogTimer(object? sender, EventArgs e)
    {
        var settings = _settings.Current.ResourceAlerts;
        foreach (var alert in _hogs.Observe(_processes.Sample(withPaths: false), settings).Take(2))
        {
            _tray.Notify(alert.Reason == HogReason.Cpu
                ? Loc.Format("monitoring.alert.cpu", alert.Name, alert.ProcessId, alert.Value, settings.Normalized().Minutes)
                : Loc.Format("monitoring.alert.memory", alert.Name, alert.ProcessId, Loc.Bytes((long)alert.Value * 1024 * 1024)));
        }
    }

    private void EnableGuard(bool enabled)
    {
        if (enabled == _guardTimer.Enabled)
        {
            return;
        }

        _guard.Reset();
        _guardTimer.Enabled = enabled;
        if (enabled)
        {
            OnGuardTimer(this, EventArgs.Empty);
        }
    }

    private void OnGuardTimer(object? sender, EventArgs e)
    {
        try
        {
            var changes = _guard.Observe();
            foreach (var change in changes.Take(2))
            {
                _tray.Notify(Loc.Format("guard." + change.Area, change.Name));
            }

            if (changes.Count > 2)
            {
                _tray.Notify(Loc.Format("guard.more", changes.Count - 2));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Anahtar ya da klasör okunurken silindi; bir sonraki tetiklemede yeniden denenir.
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        _hogTimer.Enabled = settings.ResourceAlerts.Enabled;
        EnableGuard(settings.ChangeGuard);
        if (settings.Language == _language)
        {
            return;
        }

        _language = settings.Language;
        UiCulture.Apply(settings.Language);
        _tray.RefreshTexts();
        _fab.RefreshTexts();
    }
}
