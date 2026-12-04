using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using SsayCare.App.Services;
using SsayCare.App.ViewModels;
using SsayCare.App.Views;
using SsayCare.Client;
using SsayCare.Client.Settings;
using Wpf.Ui.Appearance;

namespace SsayCare.App;

/// <summary>
/// Ana pencere sürecinin kompozisyon kökü. DI kapsayıcısı yerine elle kurulum (VARSAYIM: bir avuç servis var; tüm bağımlılıklar
/// kurucudan gelir). Tray ve yüzen buton ayrı, hafif süreçtedir (ADR-0017): bu süreç yalnızca pencere açıkken yaşar.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Ömür süreç ömrüdür; kaynaklar OnExit içinde bırakılır.")]
public partial class App
{
    private readonly List<RegisteredWaitHandle> _signalWaits = [];
    private readonly List<EventWaitHandle> _signals = [];
    private Mutex? _instance;
    private SettingsStore? _settings;
    private ShellViewModel? _shell;
    private SettingsViewModel? _settingsPage;
    private MainWindow? _main;
    private bool _watchingSystemTheme;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        var background = e.Args.Contains(UiProcesses.LegacyBackgroundArgument, StringComparer.OrdinalIgnoreCase);
        var openSettings = e.Args.Contains(UiProcesses.SettingsArgument, StringComparer.OrdinalIgnoreCase);

        // Eski "Windows ile başlat" girdisi: pencere açılmaz, yalnızca hafif tray süreci başlatılır.
        if (background)
        {
            EnsureTrayRunning();
            Shutdown();
            return;
        }

        // Oturum başına tek pencere süreci; ikinci başlatma mevcut pencereyi öne getirir.
        _instance = new Mutex(initiallyOwned: true, UiProcesses.AppInstanceName, out var created);
        if (!created)
        {
            UiProcesses.TrySignal(openSettings ? UiProcesses.ShowSettingsSignal : UiProcesses.ShowMainSignal);
            Shutdown();
            return;
        }

        _settings = new SettingsStore(SettingsStore.DefaultPath);
        _settings.WatchForExternalChanges();
        ApplyLanguage(_settings.Current.Language);

        var engine = new EngineGateway();
        var quickClean = new QuickCleanService(engine);
        var dialogs = new DialogService();
        _settingsPage = new SettingsViewModel(_settings, StartupRegistration.ForTray());
        _shell = new ShellViewModel(
            engine,
            new DashboardViewModel(engine, quickClean),
            new MaintenancePageViewModel(engine, dialogs, _settings, MaintenancePage.Cleaning),
            new MaintenancePageViewModel(engine, dialogs, _settings, MaintenancePage.Optimization),
            new HistoryViewModel(engine, dialogs),
            _settingsPage);

        _main = new MainWindow(_shell);
        MainWindow = _main;
        // Pencere kapanınca süreç biter: WPF'in GPU/D3D belleği boşta tutulmaz (tray ayrı süreçte kalır).
        _main.Closed += async (_, _) =>
        {
            await engine.DisposeAsync();
            Shutdown();
        };
        ApplyTheme(_settings.Current.Theme);
        _settings.Changed += (_, s) => ApplyTheme(s.Theme);

        Listen(UiProcesses.ShowMainSignal, ShowMain);
        Listen(UiProcesses.ShowSettingsSignal, ShowSettings);
        Listen(UiProcesses.ExitSignal, () => _main.Close());

        EnsureTrayRunning();
        if (openSettings)
        {
            ShowSettings();
        }
        else
        {
            ShowMain();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        foreach (var wait in _signalWaits)
        {
            wait.Unregister(null);
        }

        foreach (var signal in _signals)
        {
            signal.Dispose();
        }

        _settings?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Tray süreci kapalıysa (ör. kullanıcı tray'den çıktı ya da Windows ile başlatma kapalı) yeniden başlatılır.</summary>
    private static void EnsureTrayRunning()
    {
        if (!UiProcesses.IsRunning(UiProcesses.TrayInstanceName))
        {
            UiProcesses.TryStart(UiProcesses.TrayExecutable);
        }
    }

    private void Listen(string name, Action action)
    {
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, name);
        _signals.Add(signal);
        _signalWaits.Add(ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => Dispatcher.BeginInvoke(action), null, Timeout.Infinite, executeOnlyOnce: false));
    }

    private void ShowMain() => _main?.ShowAndActivate();

    private void ShowSettings()
    {
        if (_settingsPage is not null)
        {
            _shell?.Navigate(_settingsPage);
        }

        ShowMain();
    }

    /// <summary>Yalnızca arayüz dili değişir; tarih/sayı biçimi kullanıcının bölge ayarında kalır (CLAUDE.md §8).</summary>
    private static void ApplyLanguage(string language)
    {
        UiCulture.Apply(language);
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));
    }

    private void ApplyTheme(ThemePreference theme)
    {
        switch (theme)
        {
            case ThemePreference.Light:
                ApplicationThemeManager.Apply(ApplicationTheme.Light);
                break;
            case ThemePreference.Dark:
                ApplicationThemeManager.Apply(ApplicationTheme.Dark);
                break;
            default:
                ApplicationThemeManager.ApplySystemTheme();
                if (!_watchingSystemTheme && _main is not null)
                {
                    SystemThemeWatcher.Watch(_main);
                    _watchingSystemTheme = true;
                }

                break;
        }
    }

    /// <summary>Beklenmeyen UI hatası: yerel log'a yazılır, kullanıcıya kendi dilinde gösterilir; pencere düşmez.</summary>
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var log = Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath)!, "app-errors.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"{DateTimeOffset.Now:O} {e.Exception}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Log yazılamazsa da kullanıcıya gösterilir.
        }

        MessageBox.Show(ErrorText.For(e.Exception), "SSAY Care", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}

internal sealed class DialogService : IDialogService
{
    public bool Confirm(string message)
    {
        var owner = Application.Current?.MainWindow is { IsVisible: true } window ? window : null;
        var result = owner is null
            ? MessageBox.Show(message, "SSAY Care", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, "SSAY Care", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }
}
