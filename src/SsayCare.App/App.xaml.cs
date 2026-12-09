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
using SsayCare.Client.DiskMap;
using SsayCare.Client.Duplicates;
using SsayCare.Client.FileSweep;
using SsayCare.Client.Monitoring;
using SsayCare.Client.Repair;
using SsayCare.Client.Automation;
using SsayCare.Client.Rules;
using SsayCare.Client.Tools;
using SsayCare.Client.Shredding;
using SsayCare.Client.Uninstall;
using SsayCare.Client.Updates;
using SsayCare.Client.VirusTotal;
using SsayCare.Ipc.Protocol;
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
    private ResourceMonitor? _monitor;
    private static readonly System.Windows.Media.Color BrandAccent = System.Windows.Media.Color.FromRgb(0xFF, 0x7A, 0x00);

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
        ApplyBrandTheme();

        var engine = new EngineGateway();
        var startup = StartupRegistration.ForTray();
        startup.MigrateLegacyEntry();

        // İlk açılış: ana pencere kurulum sihirbazı (dil, tercihler, hazırlık) bitmeden açılmaz. Sihirbaz yarıda
        // kapatılırsa hiçbir şey kaydedilmez ve uygulama kapanır; bir sonraki açılışta yeniden sorulur.
        HealthResult? firstCheck = null;
        if (SetupWizardViewModel.IsNeeded(_settings.Current) && !RunSetup(_settings, startup, engine, out firstCheck))
        {
            Shutdown();
            return;
        }

        ApplyLanguage(_settings.Current.Language);

        var quickClean = new QuickCleanService(engine);
        var dialogs = new DialogService();
        var links = new SettingsLinkLauncher();
        _settingsPage = new SettingsViewModel(_settings, startup);
        _shell = new ShellViewModel(
            engine,
            Dashboard(engine, quickClean, firstCheck),
            new TabbedPageViewModel(
                "nav.cleaning",
                [
                    new MaintenancePageViewModel(engine, dialogs, _settings, MaintenancePage.Cleaning),
                    new MaintenancePageViewModel(engine, dialogs, _settings, MaintenancePage.Slimming),
                    new FileSweepViewModel(FileSweeper.ForThisUser(), FileSweeper.ShortcutFolders(), dialogs),
                    new MaintenancePageViewModel(engine, dialogs, _settings, MaintenancePage.Registry),
                    new ExclusionsViewModel(new ExclusionsStore(ExclusionsStore.DefaultPath), dialogs),
                    new RulesViewModel(new ImportedRulesStore(ImportedRulesStore.DefaultPath), dialogs),
                    new AutomationViewModel(new ProfileStore(ProfileStore.DefaultPath), new ProfileRunner(engine), ScheduledMaintenance.ForThisPc(), dialogs),
                ]),
            new MaintenancePageViewModel(engine, dialogs, _settings, MaintenancePage.Optimization),
            PrivacyPage(engine, dialogs, links),
            new ReportPageViewModel(engine, links, "nav.security", "security.status"),
            UpdatesPage(engine, dialogs, links),
            MonitoringPage(engine, dialogs, links),
            ToolboxPage(engine, dialogs),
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
        _monitor?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Tray süreci kapalıysa (ör. kullanıcı tray'den çıktı ya da Windows ile başlatma kapalı) yeniden başlatılır.</summary>
    private TabbedPageViewModel PrivacyPage(IEngineGateway engine, IDialogService dialogs, ISettingsLinkLauncher links)
    {
        var media = new StorageMediaDetector();
        var tools = new PrivacyTools(
            new FileShredder(new WindowsShredFileSystem(), FileShredder.DefaultProtectedRoots()),
            FreeSpaceWiper.ForThisPc(new WindowsWipeEnvironment(), media),
            media,
            FixedDrives,
            ClipboardCleaner.Clear);
        return new TabbedPageViewModel(
            "nav.privacy",
            [
                new MaintenancePageViewModel(engine, dialogs, _settings!, MaintenancePage.Privacy),
                new ReportPageViewModel(engine, links, "privacy.permissions.title", "privacy.permissions"),
                new ReportPageViewModel(engine, links, "privacy.browser-protection.title", "privacy.browser-protection"),
                new PrivacyToolsViewModel(tools, dialogs),
                new SiteNotificationsViewModel(SiteNotifications.ForThisUser()),
                new PasswordGeneratorViewModel(CopySecret),
            ]);
    }

    private TabbedPageViewModel UpdatesPage(IEngineGateway engine, IDialogService dialogs, ISettingsLinkLauncher links) => new(
        "nav.updates",
        [
            new ReportPageViewModel(engine, links, "updates.tab.status", "updates.status"),
            new WingetViewModel(WingetUpdater.ForThisUser(), _settings!, dialogs),
            new MaintenancePageViewModel(engine, dialogs, _settings!, MaintenancePage.Drivers),
        ]);

    private TabbedPageViewModel MonitoringPage(IEngineGateway engine, IDialogService dialogs, ISettingsLinkLauncher links)
    {
        _monitor = new ResourceMonitor();
        var monitor = _monitor;
        var processes = new ProcessSampler();
        return new(
            "nav.monitoring",
            [
                new MonitoringViewModel(monitor.Sample, () => processes.Sample(withPaths: false), new DispatcherUiTimer(MonitoringViewModel.Interval), new ProcessCloser(), dialogs),
                new ReportPageViewModel(engine, links, "monitoring.tab.inventory", "monitoring.inventory"),
                new SystemDetailsViewModel(SystemDetails.Read, SystemDetails.ReadProductKey, Clipboard.SetText, dialogs),
                new ActivityTimelineViewModel(ActivityTimeline.ForThisUser().ReadAsync),
            ]);
    }

    private TabbedPageViewModel ToolboxPage(IEngineGateway engine, IDialogService dialogs)
    {
        var duplicates = new DuplicateFinder(new WindowsDuplicateFileSystem());
        // VirusTotal'a yalnızca kullanıcı tıklayınca gidilir; tek istemci, kısa zaman aşımı.
        var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        return new TabbedPageViewModel(
            "nav.toolbox",
            [
                new MaintenancePageViewModel(engine, dialogs, _settings!, MaintenancePage.Repairs),
                new UserRepairsViewModel(UserRepairs.ForThisPc()),
                new UninstallerViewModel(
                    ProgramUninstaller.ForThisUser(),
                    new MaintenancePageViewModel(engine, dialogs, _settings!, MaintenancePage.Leftovers),
                    dialogs),
                new StoreAppsViewModel(new AppPackages(), dialogs),
                new DiskMapViewModel(DiskScanner.ForThisUser(), FixedDrives, dialogs),
                new DuplicatesViewModel(duplicates, new DuplicateRemover(duplicates, new ShellRecycleBin()), dialogs),
                new FileCheckViewModel(new VirusTotalClient(http, TimeProvider.System), new DpapiApiKeyVault(DpapiApiKeyVault.DefaultPath), dialogs),
                new UtilitiesViewModel(LockFinder.Find, SandboxLauncher.ForThisPc(), dialogs),
                new SystemToolsViewModel(PowerTimer.ForThisPc(), new ShellTools(), dialogs),
            ]);
    }

    private static IReadOnlyList<string> FixedDrives() =>
        [.. DriveInfo.GetDrives().Where(static d => d.DriveType == DriveType.Fixed).Select(static d => d.Name)];

    /// <summary>Windows'un belgelenmiş biçimi: parola pano geçmişine ve bulut panosuna girmez.</summary>
    private static void CopySecret(string text)
    {
        var data = new DataObject(DataFormats.UnicodeText, text);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
        Clipboard.SetDataObject(data, copy: true);
    }

    private static void EnsureTrayRunning() => StartTray();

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

    private static bool RunSetup(SettingsStore settings, StartupRegistration startup, IEngineGateway engine, out HealthResult? firstCheck)
    {
        var wizard = new SetupWizardViewModel(settings, startup, engine, StartTray, UiCulture.Apply, CultureInfo.CurrentUICulture);
        new SetupWizardWindow(wizard).ShowDialog();
        firstCheck = wizard.FirstCheck;
        return wizard.Completed;
    }

    private static DashboardViewModel Dashboard(IEngineGateway engine, QuickCleanService quickClean, HealthResult? firstCheck)
    {
        var dashboard = new DashboardViewModel(engine, quickClean);
        if (firstCheck is not null)
        {
            dashboard.ShowCheck(firstCheck);
        }

        return dashboard;
    }

    private static bool StartTray() =>
        UiProcesses.IsRunning(UiProcesses.TrayInstanceName) || UiProcesses.TryStart(UiProcesses.TrayExecutable);

    /// <summary>
    /// Yalnızca arayüz dili değişir; tarih/sayı biçimi kullanıcının bölge ayarında kalır (CLAUDE.md §8): kod bunları
    /// <see cref="CultureInfo.CurrentCulture"/> ile biçimler. XAML metin dili ise arayüz dilidir: büyük harf dönüşümü
    /// (Eyebrow'daki AllSmallCaps) metnin diline göre yapılır; bölge tr-TR iken İngilizce "Engine" "ENGİNE" olmamalı.
    /// </summary>
    private static void ApplyLanguage(string language)
    {
        UiCulture.Apply(language);
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentUICulture.IetfLanguageTag)));
    }

    /// <summary>
    /// Simurg kimliği yalnızca koyu temada tasarlanmıştır (siyah yüzeyler + turuncu ateş, Themes/Brand.xaml). WPF-UI
    /// denetimlerinin vurgusu (onay kutusu, ilerleme çubuğu, birincil düğme) sistem rengi yerine marka turuncusudur.
    /// </summary>
    private static void ApplyBrandTheme()
    {
        ApplicationThemeManager.Apply(ApplicationTheme.Dark, Wpf.Ui.Controls.WindowBackdropType.None, updateAccent: false);
        ApplicationAccentColorManager.Apply(BrandAccent, ApplicationTheme.Dark);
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

        MessageBox.Show(ErrorText.For(e.Exception), SsayCare.Core.AppInfo.ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}

internal sealed class DialogService : IDialogService
{
    public IReadOnlyList<string> PickFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, CheckFileExists = true, DereferenceLinks = false };
        return dialog.ShowDialog(Application.Current?.MainWindow) == true ? dialog.FileNames : [];
    }

    public string? PickFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = false, DereferenceLinks = false };
        return dialog.ShowDialog(Application.Current?.MainWindow) == true ? dialog.FolderName : null;
    }

    public string? PickSaveFile(string defaultName)
    {
        var extension = Path.GetExtension(defaultName);
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = defaultName, DefaultExt = extension, Filter = $"{extension[1..].ToUpperInvariant()} (*{extension})|*{extension}", DereferenceLinks = false };
        return dialog.ShowDialog(Application.Current?.MainWindow) == true ? dialog.FileName : null;
    }

    public bool Confirm(string message)
    {
        var owner = Application.Current?.MainWindow is { IsVisible: true } window ? window : null;
        var result = owner is null
            ? MessageBox.Show(message, SsayCare.Core.AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, SsayCare.Core.AppInfo.ProductName, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }
}

/// <summary>ms-settings: ve windowsdefender: bağlantılarını kabukla açar; çağıran önce RemedyLinks ile denetler.</summary>
internal sealed class SettingsLinkLauncher : ISettingsLinkLauncher
{
    public bool Open(string uri)
    {
        if (!SsayCare.Core.Reports.RemedyLinks.IsAllowed(uri))
        {
            return false;
        }

        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
