using SsayCare.App.ViewModels;
using SsayCare.Client;
using SsayCare.Core.Actions;
using SsayCare.Core.Health;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;
using SsayCare.Core.Safety;
using SsayCare.Ipc.Protocol;

namespace SsayCare.App.Tests;

public sealed class DashboardTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Opening_the_page_shows_the_stored_score_without_running_a_check()
    {
        var engine = new HealthEngine([Sample(Now.AddDays(-3), 70), Sample(Now, 90)]);
        var vm = new DashboardViewModel(engine, new QuickCleanService(engine));

        await vm.OnShownAsync();

        vm.ErrorText.Should().BeNull();
        engine.Commands.Should().NotContain(c => c is GetHealthCommand, "a check is only started by the user");
        vm.ScoreText.Should().Be(90.ToString(System.Globalization.CultureInfo.CurrentCulture));
        vm.ScoreStatus.Should().Be(ReportStatus.Good);
        vm.TrendPoints.Should().HaveCount(2);
        vm.HasMetrics.Should().BeTrue();
        vm.Metrics.Should().Contain(m => m.Then != m.Now);
    }

    [Fact]
    public async Task The_check_lists_each_deduction_with_its_source_and_unmeasured_items()
    {
        var engine = new HealthEngine([]);
        var vm = new DashboardViewModel(engine, new QuickCleanService(engine));

        await vm.CheckCommand.ExecuteAsync(null);

        vm.ErrorText.Should().BeNull();
        vm.ScoreStatus.Should().Be(ReportStatus.Bad);
        vm.Deductions.Should().ContainSingle().Which.Should().Contain("security.status/defender.realtime").And.Contain("15");
        vm.Unknown.Should().ContainSingle();
        vm.TrendCaption.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_check_from_this_session_is_not_replaced_by_the_older_stored_score()
    {
        // Kayıtlı geçmişteki son skor 90; bu oturumda (ör. ilk açılış sihirbazında) yapılan kontrol 40.
        var engine = new HealthEngine([Sample(Now.AddDays(-1), 90)]);
        var vm = new DashboardViewModel(engine, new QuickCleanService(engine));
        var check = await engine.SendAsync<HealthResult>(new GetHealthCommand(), null, CancellationToken.None);

        vm.ShowCheck(check);
        await vm.OnShownAsync();

        vm.ScoreText.Should().Be(40.ToString(System.Globalization.CultureInfo.CurrentCulture));
        vm.Deductions.Should().ContainSingle();
        engine.Commands.Count(static c => c is GetHealthCommand).Should().Be(1, "opening the page never runs a check");
    }

    [Theory]
    [InlineData(100, ReportStatus.Good)]
    [InlineData(80, ReportStatus.Good)]
    [InlineData(79, ReportStatus.Warning)]
    [InlineData(49, ReportStatus.Bad)]
    public void Score_colour_thresholds(int score, ReportStatus expected) => DashboardViewModel.StatusFor(score).Should().Be(expected);

    private static MetricSample Sample(DateTimeOffset at, int score) => new(at, score * 1_000_000L, score / 10, 20_000, 100, 4_000_000, score);

    private sealed class HealthEngine(IReadOnlyList<MetricSample> history) : IEngineGateway
    {
        public List<IpcCommand> Commands { get; } = [];

        public EngineConnectionState State => EngineConnectionState.Connected;

        public HelloResult? Session => null;

        public event EventHandler? StateChanged
        {
            add { }
            remove { }
        }

        public Task<TResult> SendAsync<TResult>(IpcCommand command, IProgress<ActionProgress>? progress, CancellationToken ct)
            where TResult : IpcResult
        {
            Commands.Add(command);
            IpcResult result = command switch
            {
                GetEngineStatusCommand => new EngineStatusResult("1.0", 3, 0),
                GetRestorePointStatusCommand => new RestorePointStatusResult(new RestorePointStatus(true, null)),
                GetMetricsHistoryCommand => new MetricsHistoryResult(history),
                GetHealthCommand => new HealthResult(
                    new HealthScore(
                        40,
                        [new HealthDeduction("security.status/defender.realtime", 15, new LocalizedText("health.fact.restore-protection"), ReportStatus.Bad)],
                        [new LocalizedText("health.fact.reclaimable-unknown")],
                        Now),
                    Sample(Now, 40)),
                _ => throw new NotSupportedException(command.GetType().Name),
            };
            return Task.FromResult((TResult)result);
        }
    }
}
