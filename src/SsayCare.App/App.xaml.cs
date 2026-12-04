using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using SsayCare.App.Services;
using SsayCare.App.Tray;
using SsayCare.App.ViewModels;
using SsayCare.App.Views;
using SsayCare.Localization;
using Wpf.Ui.Appearance;

namespace SsayCare.App;

/// <summary>
/// Kompozisyon kökü. DI kapsayıcısı yerine elle kurulum (VARSAYIM: UI'da bir avuç servis var; kapsayıcı paketi
/// yüzen butonun bellek bütçesine katkı yapmadan aynı test edilebilirliği sağlamaz — tüm bağımlılıklar kurucudan gelir).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Ömür süreç ömrüdür; kaynaklar ExitApplication/OnExit içinde bırakılır.")]
public partial class App
{
    private const string InstanceMutexName = @"Local\SsayCare.App";
    private const string ShowSignalName = @"Local\SsayCare.App.Show";

    private Mutex? _instance;
    private EventWaitHandle? _showSignal;
    private RegisteredWaitHandle? _showWait;
    private EngineGateway? _engine;
    private TrayIcon? _tray;
    private MainWindow? _main;
    private Func<MainWindow>? _createMain;
    private SettingsStore? _settingsStore;
    private FloatingButtonWindow? _fab;
    private bool _watchingSystemTheme;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        // Oturum başına tek örnek; ikinci başlatma mevcut pencereyi öne getirir.
        _instance = new Mutex(initiallyOwned: true, InstanceMutexName, out var created);
        if (!created)
        {
            if (EventWaitHandle.TryOpenExisting(ShowSignalName, out var existing))
            {
                using (existing)
                {
                    existing.Set();
                }
            }

            Shutdown();
            return;
        }

        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(ShowMain), null, Timeout.Infinite, executeOnlyOnce: false);

        var settings = new SettingsStore(SettingsStore.DefaultPath);
        _settingsStore = settings;
        ApplyLanguage(settings.Current.Language);

        _engine = new EngineGateway();
        QuickCleanService? quickClean = null;
        _tray = new TrayIcon(settings, ShowMain, () => quickClean!.RunAsync(), ExitApplication);
        quickClean = new QuickCleanService(_engine, _tray);

        var dialogs = new DialogService();
        var settingsPage = new SettingsViewModel(settings, new StartupRegistration(Environment.ProcessPath!));
        var shell = new ShellViewModel(
            _engine,
            new DashboardViewModel(_engine, quickClean),
            new CleaningViewModel(_engine, dialogs, settings),
            new HistoryViewModel(_engine, dialogs),
            settingsPage);
        // Ana pencere ilk gösterimde kurulur: "Windows ile başlat" (yalnızca tray + yüzen buton) modunda FluentWindow,
        // Mica ve sayfa şablonları belleğe alınmaz (yüzen buton bellek bütçesi, CLAUDE.md §7).
        _createMain = () => new MainWindow(shell);
        ApplyTheme(settings.Current.Theme);
        settings.Changed += (_, s) => ApplyTheme(s.Theme);

        var fab = new FloatingButtonViewModel(
            _engine,
            quickClean,
            new SystemSnapshot(),
            ShowMain,
            () =>
            {
                shell.Navigate(settingsPage);
                ShowMain();
            },
            () => _fab?.HideForSession(),
            () => _fab?.ResetPosition());
        _fab = new FloatingButtonWindow(fab, settings, _tray);
        _fab.UpdateVisibility();

        if (!e.Args.Contains(StartupRegistration.BackgroundArgument, StringComparer.OrdinalIgnoreCase))
        {
            ShowMain();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWait?.Unregister(null);
        _showSignal?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void ShowMain()
    {
        if (_main is null && _createMain is not null)
        {
            _main = _createMain();
            MainWindow = _main;
            ApplyTheme(_settingsStore!.Current.Theme);
        }

        _main?.ShowAndActivate();
    }

    private async void ExitApplication()
    {
        if (_main is not null)
        {
            _main.AllowClose = true;
            _main.Close();
        }

        _fab?.Close();
        _tray?.Dispose();
        if (_engine is not null)
        {
            await _engine.DisposeAsync();
        }

        Shutdown();
    }

    /// <summary>Yalnızca arayüz dili değişir; tarih/sayı biçimi kullanıcının bölge ayarında kalır (CLAUDE.md §8).</summary>
    private static void ApplyLanguage(string language)
    {
        var culture = Loc.SupportedCultures.FirstOrDefault(c => string.Equals(c.Name, language, StringComparison.OrdinalIgnoreCase));
        if (culture is not null)
        {
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }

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

        FloatingButton.FabPalette.Apply(Resources, ApplicationThemeManager.GetAppTheme() != ApplicationTheme.Light);
    }

    /// <summary>Beklenmeyen UI hatası: yerel log'a yazılır, kullanıcıya kendi dilinde gösterilir; tray uygulaması düşmez.</summary>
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
