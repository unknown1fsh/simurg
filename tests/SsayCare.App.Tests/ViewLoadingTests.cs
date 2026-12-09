using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using SsayCare.App.ViewModels;
using SsayCare.App.Views;
using SsayCare.Client.Duplicates;
using SsayCare.Client.FileSweep;
using SsayCare.Client.Monitoring;
using SsayCare.Client.Rules;
using SsayCare.Client.Tools;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;

namespace SsayCare.App.Tests;

/// <summary>
/// XAML hataları (yanlış türde <c>x:Static</c>, eksik kaynak anahtarı) derlemede değil, sayfa ilk açıldığında patlar.
/// Her sayfa uygulamanın gerçek kaynaklarıyla STA iş parçacığında kurulur ve yerleştirilir.
/// </summary>
public sealed class ViewLoadingTests
{
    // Application tek örneklidir ve oluşturulduğu iş parçacığına bağlıdır: tüm sayfa testleri aynı STA iş parçacığında koşar.
    private static readonly Lazy<StaWorker> Worker = new(() => new StaWorker());

    public static TheoryData<Type> Views() => [typeof(DashboardView), typeof(MaintenanceView), typeof(HistoryView), typeof(SettingsView), typeof(ComingSoonView), typeof(ReportView), typeof(TabbedPageView), typeof(PrivacyToolsView), typeof(WingetView), typeof(UserRepairsView), typeof(UninstallerView), typeof(DiskMapView), typeof(DuplicatesView), typeof(FileCheckView), typeof(RulesView), typeof(AutomationView), typeof(StoreAppsView), typeof(UtilitiesView), typeof(FileSweepView), typeof(ExclusionsView), typeof(SiteNotificationsView), typeof(PasswordGeneratorView), typeof(SystemDetailsView), typeof(ActivityTimelineView), typeof(SystemToolsView)];

    [Theory]
    [MemberData(nameof(Views))]
    public void Page_xaml_loads_with_application_resources(Type viewType) => Worker.Value.Run(() =>
    {
        EnsureApplicationResources();
        var view = (UserControl)Activator.CreateInstance(viewType)!;
        view.Measure(new Size(1000, 800));
        view.Arrange(new Rect(0, 0, 1000, 800));
        view.UpdateLayout();
    });

    /// <summary>Liste şablonları ancak veri varken kurulur; hatalı bağlama ya da kaynak burada ortaya çıkar.</summary>
    [Fact]
    public void Pages_with_lists_load_with_data() => Worker.Value.Run(() =>
    {
        EnsureApplicationResources();
        var dialogs = NSubstitute.Substitute.For<SsayCare.App.Services.IDialogService>();
        var temp = Path.GetTempPath();

        var sweep = new FileSweepViewModel(new FileSweeper([], static _ => null, NSubstitute.Substitute.For<IRecycleBin>(), TimeProvider.System), [], dialogs);
        sweep.Folders.Add(@"D:\Media");
        sweep.Items.Add(new SweepItemViewModel(new SweepItem(@"D:\Media\a-rather-long-folder-name\disk-image.iso", 4_700_000_000, DateTime.UtcNow, false)));
        sweep.Items.Add(new SweepItemViewModel(new SweepItem(@"D:\Media\old.lnk", 900, DateTime.UtcNow, false, @"C:\Gone\app.exe")));

        var exclusions = new ExclusionsViewModel(new ExclusionsStore(Path.Combine(temp, "ssaycare-no-such-file.txt")), dialogs);
        exclusions.Paths.Add(@"D:\Keep");

        var sites = new SiteNotificationsViewModel(new SiteNotifications([], static _ => false));
        sites.Sites.Add(new SiteNotificationRow(new SiteNotification(new ChromiumBrowser("Chrome", temp, "chrome"), temp, "Default", "https://news.example:443,*"), "https://news.example:443", "Chrome · Default"));

        var details = new SystemDetailsViewModel(static () => [], static () => null, static _ => { }, dialogs);
        details.Rows.Add(new DetailRow("Windows", "Windows 11 Pro"));

        var timeline = new ActivityTimelineViewModel(static _ => Task.FromResult<IReadOnlyList<Activity>>([]));
        timeline.Rows.Add(new DetailRow("09.12.2026 10:00", "Windows"));

        var processes = new List<ProcessSample> { new(7, null, "app", 1_000_000, 1_000_000, 12, null) };
        var monitoring = new MonitoringViewModel(static () => new LiveSample(12, 25, 4_000_000_000, 16_000_000_000, 3, 1000), () => processes, NSubstitute.Substitute.For<IUiTimer>());
        monitoring.OnShownAsync().GetAwaiter().GetResult();

        Show(new FileSweepView(), sweep);
        Show(new ExclusionsView(), exclusions);
        Show(new SiteNotificationsView(), sites);
        Show(new SystemDetailsView(), details);
        Show(new ActivityTimelineView(), timeline);
        Show(new PasswordGeneratorView(), new PasswordGeneratorViewModel(static _ => { }));
        Show(new SystemToolsView(), new SystemToolsViewModel(PowerTimer.ForThisPc(), NSubstitute.Substitute.For<IShellTools>(), dialogs));
        Show(new MonitoringView(), monitoring);
    });

    private static void Show(UserControl view, object viewModel)
    {
        view.DataContext = viewModel;
        view.Measure(new Size(1000, 800));
        view.Arrange(new Rect(0, 0, 1000, 800));
        view.UpdateLayout();
    }

    [Fact]
    public void Setup_wizard_window_loads_with_application_resources() => Worker.Value.Run(() =>
    {
        EnsureApplicationResources();
        var window = new SetupWizardWindow(new SsayCare.App.ViewModels.SetupWizardViewModel(
            new NullStore(), new NullStartup(), new NullEngine(), static () => true, static _ => { }, new System.Globalization.CultureInfo("tr-TR")));
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(520, 800));
        content.Arrange(new Rect(0, 0, 520, 800));
        content.UpdateLayout();
        window.Close();
    });

    private sealed class NullStore : SsayCare.Client.Settings.ISettingsStore
    {
        public SsayCare.Client.Settings.AppSettings Current { get; } = new();

        public event EventHandler<SsayCare.Client.Settings.AppSettings>? Changed { add { } remove { } }

        public void Update(Func<SsayCare.Client.Settings.AppSettings, SsayCare.Client.Settings.AppSettings> change)
        {
        }
    }

    private sealed class NullStartup : SsayCare.Client.Settings.IStartupRegistration
    {
        public bool IsEnabled => false;

        public void SetEnabled(bool enabled)
        {
        }
    }

    private sealed class NullEngine : SsayCare.Client.IEngineGateway
    {
        public SsayCare.Client.EngineConnectionState State => SsayCare.Client.EngineConnectionState.Unavailable;

        public SsayCare.Ipc.Protocol.HelloResult? Session => null;

        public event EventHandler? StateChanged { add { } remove { } }

        public Task<TResult> SendAsync<TResult>(SsayCare.Ipc.Protocol.IpcCommand command, IProgress<SsayCare.Core.Actions.ActionProgress>? progress, CancellationToken ct)
            where TResult : SsayCare.Ipc.Protocol.IpcResult => throw new NotSupportedException();
    }

    private static void EnsureApplicationResources()
    {
        if (Application.Current is not null)
        {
            return;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
        app.Resources.MergedDictionaries.Add(new ControlsDictionary());
        // App.xaml ile aynı sıra: Styles.xaml, Brand.xaml'deki renk ve fırçalara başvurur.
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Simurg;component/Themes/Brand.xaml") });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Simurg;component/Themes/Styles.xaml") });
    }

    private sealed class StaWorker
    {
        private readonly System.Collections.Concurrent.BlockingCollection<(Action Action, TaskCompletionSource Done)> _queue = [];

        public StaWorker()
        {
            var thread = new Thread(() =>
            {
                foreach (var (action, done) in _queue.GetConsumingEnumerable())
                {
                    try
                    {
                        action();
                        done.SetResult();
                    }
                    catch (Exception ex)
                    {
                        done.SetException(ex);
                    }
                }
            })
            { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public void Run(Action action)
        {
            var done = new TaskCompletionSource();
            _queue.Add((action, done));
            try
            {
                done.Task.GetAwaiter().GetResult();
            }
            catch (AggregateException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            }
        }
    }
}
