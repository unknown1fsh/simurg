using SsayCare.Client;
using SsayCare.Client.GameMode;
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

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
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
