using SsayCare.App.ViewModels;
using SsayCare.Client.Monitoring;
using SsayCare.Client.Settings;

namespace SsayCare.App.Tests;

public sealed class MonitoringPageTests
{
    private static readonly LiveSample Live = new(42, 50, 8L << 30, 16L << 30, null, null);

    [Fact]
    public async Task Sampling_runs_only_while_the_page_is_shown()
    {
        var timer = new ManualTimer();
        var samples = 0;
        var vm = new MonitoringViewModel(() => { samples++; return Live; }, static () => [], timer);

        timer.IsRunning.Should().BeFalse("nothing is sampled before the page is opened");
        await vm.OnShownAsync();
        timer.IsRunning.Should().BeTrue();
        samples.Should().Be(1);

        vm.OnHidden();
        timer.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task Leaving_the_tab_or_the_page_stops_the_timer()
    {
        var timer = new ManualTimer();
        var live = new MonitoringViewModel(() => Live, static () => [], timer);
        var other = new MonitoringViewModel(() => Live, static () => [], new ManualTimer());
        var page = new TabbedPageViewModel("nav.monitoring", [live, other]);

        await page.OnShownAsync();
        timer.IsRunning.Should().BeTrue();
        page.SelectedTab = other;
        timer.IsRunning.Should().BeFalse();

        page.SelectedTab = live;
        await live.OnShownAsync();
        page.OnHidden();
        timer.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task The_busiest_processes_are_shown_and_unknown_values_are_marked()
    {
        ProcessSample[] processes =
        [
            new(10, null, "quiet", null, 900L << 20, 1, null),
            new(11, null, "busy", null, 100L << 20, 60, null),
            new(12, null, "protected", null, null, null, null),
            new(0, null, "Idle", null, null, 99, null),
        ];
        var vm = new MonitoringViewModel(() => Live, () => processes, new ManualTimer());

        await vm.RefreshAsync();
        vm.TopProcesses.Select(static p => p.Name).Should().Equal("busy", "quiet", "protected");
        vm.TopProcesses[^1].Cpu.Should().Be("–");
        vm.DiskText.Should().NotBeNullOrEmpty("an unmeasured value says so instead of showing zero");

        vm.SortByMemory = true;
        vm.TopProcesses[0].Name.Should().Be("quiet");
    }

    [Fact]
    public async Task A_sampling_failure_is_shown_as_text()
    {
        var vm = new MonitoringViewModel(static () => throw new UnauthorizedAccessException(), static () => [], new ManualTimer());

        await vm.RefreshAsync();

        vm.ErrorText.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void Alert_settings_are_saved_clamped()
    {
        var store = new MemoryStore();
        var vm = new SettingsViewModel(store, NSubstitute.Substitute.For<IStartupRegistration>());

        vm.AlertsEnabled.Should().BeFalse();
        vm.AlertsEnabled = true;
        vm.AlertCpuPercent = 1;

        store.Current.ResourceAlerts.Enabled.Should().BeTrue();
        store.Current.ResourceAlerts.CpuPercent.Should().Be(ResourceAlertSettings.MinCpuPercent);
    }

    private sealed class ManualTimer : IUiTimer
    {
        public event EventHandler? Tick;

        public bool IsRunning { get; private set; }

        public void BeginTicking() => IsRunning = true;

        public void EndTicking() => IsRunning = false;

        public void Fire() => Tick?.Invoke(this, EventArgs.Empty);
    }

    private sealed class MemoryStore : ISettingsStore
    {
        public AppSettings Current { get; private set; } = new();

        public event EventHandler<AppSettings>? Changed;

        public void Update(Func<AppSettings, AppSettings> change)
        {
            Current = change(Current);
            Changed?.Invoke(this, Current);
        }
    }
}
