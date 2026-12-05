using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using SsayCare.App.Views;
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

    public static TheoryData<Type> Views() => [typeof(DashboardView), typeof(MaintenanceView), typeof(HistoryView), typeof(SettingsView), typeof(ComingSoonView), typeof(ReportView), typeof(TabbedPageView), typeof(PrivacyToolsView), typeof(WingetView), typeof(UserRepairsView), typeof(UninstallerView), typeof(DiskMapView), typeof(DuplicatesView), typeof(FileCheckView), typeof(RulesView), typeof(AutomationView), typeof(StoreAppsView), typeof(UtilitiesView)];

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
