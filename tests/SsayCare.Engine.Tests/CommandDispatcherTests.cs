using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Reports;
using SsayCare.Core.Safety;
using SsayCare.Engine.Commands;
using SsayCare.Engine.Ipc;
using SsayCare.Engine.Tests.Fakes;
using SsayCare.Ipc.Protocol;
using SsayCare.Safety.Journal;
using SsayCare.Testing;

namespace SsayCare.Engine.Tests;

public sealed class CommandDispatcherTests : IAsyncLifetime
{
    private const string Alice = "S-1-5-21-1-1-1-1001";
    private const string Bob = "S-1-5-21-1-1-1-1002";

    private readonly TempDirectory _temp = new();
    private readonly FakeClock _clock = new();
    private readonly InMemoryRegistry _registry = new();
    private readonly FakeRestorePoints _restorePoints = new();
    private readonly List<CallerContext> _callers = [];
    private readonly InMemoryMetricsStore _metrics = new();
    private SqliteChangeJournal _journal = null!;

    public async ValueTask InitializeAsync() =>
        _journal = await SqliteChangeJournal.OpenAsync(_temp.Combine("journal.db"), _clock, CancellationToken.None);

    public ValueTask DisposeAsync()
    {
        _callers.ForEach(c => c.Dispose());
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Unknown_action_is_rejected()
    {
        var act = () => Send(Dispatcher(), Caller(Alice), new AnalyzeCommand(new ActionId("cleaning.not.registered"), new AnalyzeOptions()));
        await act.Should().ThrowAsync<ActionNotFoundException>();
    }

    [Theory]
    [InlineData(@"..\Windows")]
    [InlineData("a;b")]
    [InlineData("\"quoted\"")]
    [InlineData("   ")]
    public async Task An_analysis_hint_that_could_be_a_path_or_command_is_rejected(string hint)
    {
        var d = Dispatcher(Action(ActionScope.CurrentUser));

        var act = () => Send(d, Caller(Alice), new AnalyzeCommand(new ActionId("test.registry.tweak"), new AnalyzeOptions(Hint: hint)));

        await act.Should().ThrowAsync<InvalidCommandOptionException>().WithMessage("*hint*");
        (await Send(d, Caller(Alice), new AnalyzeCommand(new ActionId("test.registry.tweak"), new AnalyzeOptions(Hint: "Contoso App 2.0")))).Should().BeOfType<AnalyzeResult>();
    }

    [Fact]
    public async Task Machine_scope_requires_administrator()
    {
        var d = Dispatcher(Action(ActionScope.Machine));

        var act = () => Analyze(d, Caller(Alice));
        await act.Should().ThrowAsync<UnauthorizedActionException>();

        (await Analyze(d, Caller(Bob, admin: true))).Findings.Should().HaveCount(2);
    }

    [Fact]
    public async Task Analyze_then_apply_changes_state_and_completes_changeset()
    {
        var d = Dispatcher(Action());
        var alice = Caller(Alice);
        var analysis = await Analyze(d, alice);

        var result = (ApplyCommandResult)await Send(d, alice, new ApplyCommand(analysis.Id, [new FindingId("a")], new ApplyOptions()));

        _registry.GetValue(new RegistryValuePath(RegistryTweakAction.Key, "a")).Should().Be(RegistryValue.FromDWord(1));
        _registry.GetValue(new RegistryValuePath(RegistryTweakAction.Key, "b")).Should().BeNull();
        (await _journal.GetChangesetAsync(result.Result.Changeset, CancellationToken.None))!.Outcome.Should().Be(ChangesetOutcome.Completed);
    }

    [Fact]
    public async Task An_analysis_can_be_applied_only_once()
    {
        var d = Dispatcher(Action());
        var alice = Caller(Alice);
        var analysis = await Analyze(d, alice);
        await Send(d, alice, new ApplyCommand(analysis.Id, [new FindingId("a")], new ApplyOptions()));

        var again = () => Send(d, alice, new ApplyCommand(analysis.Id, [new FindingId("a")], new ApplyOptions()));
        await again.Should().ThrowAsync<AnalysisExpiredException>();
    }

    [Fact]
    public async Task Injected_findings_are_rejected_before_any_changeset_is_opened()
    {
        var d = Dispatcher(Action());
        var alice = Caller(Alice);
        var analysis = await Analyze(d, alice);

        var act = () => Send(d, alice, new ApplyCommand(analysis.Id, [new FindingId("a"), new FindingId("injected")], new ApplyOptions()));

        await act.Should().ThrowAsync<InvalidApplyPlanException>();
        (await _journal.ListChangesetsAsync(10, CancellationToken.None)).Should().BeEmpty();
        _registry.WriteCount.Should().Be(0);
    }

    [Fact]
    public async Task Another_users_analysis_is_invisible()
    {
        var d = Dispatcher(Action());
        var analysis = await Analyze(d, Caller(Alice));

        var act = () => Send(d, Caller(Bob, admin: true), new ApplyCommand(analysis.Id, [new FindingId("a")], new ApplyOptions()));
        await act.Should().ThrowAsync<AnalysisExpiredException>();
    }

    [Fact]
    public async Task Expired_analysis_is_rejected()
    {
        var d = Dispatcher(Action());
        var alice = Caller(Alice);
        var analysis = await Analyze(d, alice);
        _clock.Advance(TimeSpan.FromMinutes(16));

        var act = () => Send(d, alice, new ApplyCommand(analysis.Id, [new FindingId("a")], new ApplyOptions()));
        await act.Should().ThrowAsync<AnalysisExpiredException>();
    }

    [Fact]
    public async Task Unsupported_os_is_rejected()
    {
        var descriptor = new ActionDescriptor(
            new ActionId("test.future.only"),
            ActionCategory.Optimization,
            new LocalizedText("t"),
            new LocalizedText("d"),
            RiskLevel.Safe,
            Reversibility.FullyReversible,
            ActionScope.CurrentUser,
            requiresReboot: false,
            requiresRestorePoint: false,
            new OsRequirement(30000, null, EditionSet.All, ArchitectureSet.All));
        var d = Dispatcher(new RegistryTweakAction(descriptor, _registry));

        var act = () => Analyze(d, Caller(Alice), "test.future.only");
        await act.Should().ThrowAsync<UnauthorizedActionException>().WithMessage("*not supported*");
    }

    [Fact]
    public async Task Moderate_action_records_restore_point_in_changeset()
    {
        var d = Dispatcher(Action(risk: RiskLevel.Moderate));
        var alice = Caller(Alice);
        var analysis = await Analyze(d, alice);

        var result = (ApplyCommandResult)await Send(d, alice, new ApplyCommand(analysis.Id, [new FindingId("a")], new ApplyOptions()));

        result.RestorePoint!.Outcome.Should().Be(RestorePointOutcome.Created);
        var entries = await _journal.GetEntriesAsync(result.Result.Changeset, CancellationToken.None);
        entries[0].Record.Should().BeOfType<RestorePointCreated>();
    }

    [Fact]
    public async Task Frequency_limited_restore_point_requires_explicit_consent()
    {
        _restorePoints.NextOutcome = RestorePointOutcome.SkippedFrequencyLimit;
        var d = Dispatcher(Action(risk: RiskLevel.Moderate));
        var alice = Caller(Alice);

        var first = await Analyze(d, alice);
        var refused = () => Send(d, alice, new ApplyCommand(first.Id, [new FindingId("a")], new ApplyOptions()));
        await refused.Should().ThrowAsync<RestorePointRequiredException>();
        _registry.WriteCount.Should().Be(0);

        var second = await Analyze(d, alice);
        await Send(d, alice, new ApplyCommand(second.Id, [new FindingId("a")], new ApplyOptions(ProceedWithoutNewRestorePoint: true)));
        _registry.WriteCount.Should().Be(1);
    }

    [Fact]
    public async Task Disabled_system_protection_blocks_moderate_actions()
    {
        _restorePoints.NextOutcome = RestorePointOutcome.ProtectionDisabled;
        var d = Dispatcher(Action(risk: RiskLevel.Moderate));
        var alice = Caller(Alice);
        var analysis = await Analyze(d, alice);

        var act = () => Send(d, alice, new ApplyCommand(analysis.Id, [new FindingId("a")], new ApplyOptions(ProceedWithoutNewRestorePoint: true)));
        await act.Should().ThrowAsync<RestorePointException>();
        _registry.WriteCount.Should().Be(0);
    }

    [Fact]
    public async Task Rollback_is_limited_to_owner_or_admin_and_restores_state()
    {
        var d = Dispatcher(Action());
        var alice = Caller(Alice);
        var analysis = await Analyze(d, alice);
        var applied = (ApplyCommandResult)await Send(d, alice, new ApplyCommand(analysis.Id, [new FindingId("a"), new FindingId("b")], new ApplyOptions()));

        var byBob = () => Send(d, Caller(Bob), new RollbackCommand(applied.Result.Changeset));
        await byBob.Should().ThrowAsync<UnauthorizedActionException>();

        var result = (RollbackCommandResult)await Send(d, alice, new RollbackCommand(applied.Result.Changeset));

        result.Result.RolledBack.Should().Be(2);
        _registry.GetValue(new RegistryValuePath(RegistryTweakAction.Key, "a")).Should().BeNull();
    }

    [Fact]
    public async Task Standard_users_see_only_their_own_history()
    {
        var d = Dispatcher(Action());
        var alice = Caller(Alice);
        var bob = Caller(Bob);
        await Send(d, alice, new ApplyCommand((await Analyze(d, alice)).Id, [new FindingId("a")], new ApplyOptions()));
        await Send(d, bob, new ApplyCommand((await Analyze(d, bob)).Id, [new FindingId("b")], new ApplyOptions()));

        ((ChangesetListResult)await Send(d, alice, new ListChangesetsCommand(10))).Changesets.Should().ContainSingle(c => c.InitiatedBySid == Alice);
        ((ChangesetListResult)await Send(d, Caller("S-1-5-21-9", admin: true), new ListChangesetsCommand(10))).Changesets.Should().HaveCount(2);
    }

    [Fact]
    public async Task Quick_clean_applies_only_eligible_safe_actions_from_the_policy()
    {
        var safe = new RegistryTweakAction(Builders.Descriptor(id: "test.quick.safe"), _registry);
        var risky = new RegistryTweakAction(Builders.Descriptor(id: "test.quick.risky", risk: RiskLevel.Moderate, requiresRestorePoint: true), _registry);
        var machine = new RegistryTweakAction(Builders.Descriptor(id: "test.quick.machine", scope: ActionScope.Machine), _registry);
        var notInPolicy = new RegistryTweakAction(Builders.Descriptor(id: "test.quick.other"), _registry);
        var d = Dispatcher(new QuickCleanPolicy([safe.Descriptor.Id, risky.Descriptor.Id, machine.Descriptor.Id]), safe, risky, machine, notInPolicy);

        var result = (QuickCleanResult)await Send(d, Caller(Alice), new QuickCleanCommand());

        result.Items.Should().ContainSingle().Which.Action.Should().Be(safe.Descriptor.Id);
        result.Items[0].Changeset.Should().NotBeNull();
        _restorePoints.Created.Should().Be(0, "quick clean never runs actions that need a restore point");
        (await _journal.ListChangesetsAsync(10, CancellationToken.None)).Should().ContainSingle();
    }

    [Fact]
    public async Task Quick_clean_without_a_policy_does_nothing()
    {
        var d = Dispatcher(Action());

        var result = (QuickCleanResult)await Send(d, Caller(Alice), new QuickCleanCommand());

        result.Items.Should().BeEmpty();
        (await _journal.ListChangesetsAsync(10, CancellationToken.None)).Should().BeEmpty();
    }


    [Fact]
    public async Task Health_scores_from_reports_analyzes_without_applying_and_records_at_most_hourly()
    {
        var report = new BadSecurityReport();
        var safe = new RegistryTweakAction(Builders.Descriptor(id: "test.quick.safe"), _registry);
        var d = Dispatcher(new QuickCleanPolicy([safe.Descriptor.Id]), [report], safe);
        var alice = Caller(Alice);

        var first = (HealthResult)await Send(d, alice, new GetHealthCommand());
        _clock.Advance(TimeSpan.FromMinutes(30));
        await Send(d, alice, new GetHealthCommand());
        _clock.Advance(TimeSpan.FromMinutes(31));
        await Send(d, alice, new GetHealthCommand());

        first.Score.Value.Should().Be(85);
        first.Score.Deductions.Should().ContainSingle().Which.Source.Should().Be("security.status/defender.realtime");
        first.Current.ProcessCount.Should().Be(120);
        (await _journal.ListChangesetsAsync(10, CancellationToken.None)).Should().BeEmpty("the health check never applies anything");
        _metrics.Samples.Should().HaveCount(2);

        var history = (MetricsHistoryResult)await Send(d, alice, new GetMetricsHistoryCommand(500));
        history.Samples.Should().HaveCount(2);
        ((MetricsHistoryResult)await Send(d, Caller(Bob), new GetMetricsHistoryCommand(30))).Samples.Should().BeEmpty("history is per user");
    }

    [Fact]
    public async Task Reports_are_listed_and_generated_read_only_and_unknown_ids_are_rejected()
    {
        var report = new StaticReport("security.test-status", ActionScope.Machine);
        var d = Dispatcher(new QuickCleanPolicy([]), [report]);
        var standardUser = Caller(Alice);

        var list = (ReportCatalogResult)await Send(d, standardUser, new ListReportsCommand());
        var result = (ReportResult)await Send(d, standardUser, new GetReportCommand(new ActionId("security.test-status")));
        var unknown = () => Send(d, standardUser, new GetReportCommand(new ActionId("security.not-registered")));

        list.Reports.Should().ContainSingle().Which.Id.Value.Should().Be("security.test-status");
        result.Report.Sections.Should().ContainSingle();
        await unknown.Should().ThrowAsync<ActionNotFoundException>();
        (await _journal.ListChangesetsAsync(10, CancellationToken.None)).Should().BeEmpty("reports never open a changeset");
    }

    [Fact]
    public void Report_ids_may_not_collide_with_action_ids()
    {
        var actions = new ActionCatalog([new SingletonProvider(Action())]);

        var act = () => new ReportCatalog([new StaticReport("test.registry.tweak", ActionScope.CurrentUser)], actions);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task Settings_drift_reports_values_changed_back_and_ignores_rolled_back_or_matching_ones()
    {
        var path = new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\Policies\Test"), "Value");
        var other = new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\Policies\Test"), "Other");
        var undone = new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\Policies\Test"), "Undone");
        await RecordAsync(Alice, (path, ChangeState.Applied), (other, ChangeState.Verified), (undone, ChangeState.RolledBack));
        _registry.SetValue(path, RegistryValue.FromDWord(0));
        _registry.SetValue(other, RegistryValue.FromDWord(1));
        var d = Dispatcher();

        var alice = (SettingsDriftResult)await Send(d, Caller(Alice), new GetSettingsDriftCommand());
        var bob = (SettingsDriftResult)await Send(d, Caller(Bob), new GetSettingsDriftCommand());

        alice.CheckedValues.Should().Be(2);
        alice.Items.Should().ContainSingle().Which.Should().Match<DriftItem>(static i => i.Expected == "1" && i.Current == "0" && i.Target.EndsWith("[Value]"));
        bob.Items.Should().BeEmpty("user-scoped settings of another account are read from that account's hive only");
        _registry.GetValue(path).Should().Be(RegistryValue.FromDWord(0), "drift is reported, never re-applied");
    }

    private async Task RecordAsync(string sid, params (RegistryValuePath Path, ChangeState State)[] values)
    {
        var changeset = await _journal.BeginChangesetAsync(new ChangesetInfo(new ActionId("test.registry.tweak"), AnalysisId.New(), ActionScope.CurrentUser, sid), CancellationToken.None);
        foreach (var (path, state) in values)
        {
            await using var change = await _journal.PrepareAsync(changeset, new RegistryValueSet(path, null, RegistryValue.FromDWord(1)), CancellationToken.None);
            await change.CommitAsync(CancellationToken.None);
            if (state != ChangeState.Applied)
            {
                await _journal.SetEntryStateAsync(change.EntryId, state, null, CancellationToken.None);
            }
        }

        await _journal.CompleteChangesetAsync(changeset, ChangesetOutcome.Completed, CancellationToken.None);
    }

    private static Task<IpcResult> Send(CommandDispatcher d, CallerContext c, IpcCommand cmd) =>
        d.DispatchAsync(c, cmd, new Progress<ActionProgress>(), CancellationToken.None);

    private static async Task<AnalysisResult> Analyze(CommandDispatcher d, CallerContext c, string id = "test.registry.tweak") =>
        ((AnalyzeResult)await Send(d, c, new AnalyzeCommand(new ActionId(id), new AnalyzeOptions()))).Analysis;

    private CallerContext Caller(string sid, bool admin = false)
    {
        var caller = Callers.Create(sid, admin);
        _callers.Add(caller);
        return caller;
    }

    private CommandDispatcher Dispatcher(params IMaintenanceAction[] actions) => Dispatcher(new QuickCleanPolicy([]), actions);

    private CommandDispatcher Dispatcher(QuickCleanPolicy quickClean, params IMaintenanceAction[] actions) => Dispatcher(quickClean, null, actions);

    private CommandDispatcher Dispatcher(QuickCleanPolicy quickClean, IReadOnlyList<IReportProvider>? reports, params IMaintenanceAction[] actions) =>
        new(
            new ActionCatalog(actions.Select(static a => new SingletonProvider(a))),
            new AnalysisCache(_clock, TimeSpan.FromMinutes(15)),
            _journal,
            _restorePoints,
            new FakeOs(TestOs.Win11Pro24H2),
            new FakeScopedFactory(_journal, _registry, _clock, _temp.Path),
            quickClean,
            new ReportCatalog(reports ?? []),
            Drift(),
            new HealthService(HealthPolicy.Default, new ReportCatalog(reports ?? []), new FakeScopedFactory(_journal, _registry, _clock, _temp.Path), _restorePoints, new FakeMetricsProbe(), _metrics, _clock));

    private SettingsDriftDetector Drift() =>
        new(_journal, new FakeScopedFactory(_journal, _registry, _clock, _temp.Path), new DriftPolicy(new HashSet<ActionId> { new("test.registry.tweak") }));

    private RegistryTweakAction Action(ActionScope scope = ActionScope.CurrentUser, RiskLevel risk = RiskLevel.Safe) =>
        new(Builders.Descriptor(id: "test.registry.tweak", scope: scope, risk: risk, requiresRestorePoint: risk >= RiskLevel.Moderate), _registry);
}

internal sealed class StaticReport(string id, ActionScope scope) : IReportProvider
{
    public ReportDescriptor Descriptor { get; } = new(new ActionId(id), ActionCategory.Security, new LocalizedText("t"), new LocalizedText("d"), scope);

    public Task<Report> GenerateAsync(ReportEnvironment environment, CancellationToken ct) =>
        Task.FromResult(new Report(Descriptor.Id, environment.Context.Clock.UtcNow, [new ReportSection("s", new LocalizedText("t"), [new ReportItem("i", new LocalizedText("t"), ReportStatus.Good)])]));
}

internal sealed class BadSecurityReport : IReportProvider
{
    public ReportDescriptor Descriptor { get; } = new(new ActionId("security.status"), ActionCategory.Security, new LocalizedText("t"), new LocalizedText("d"), ActionScope.Machine);

    public Task<Report> GenerateAsync(ReportEnvironment environment, CancellationToken ct) =>
        Task.FromResult(new Report(Descriptor.Id, environment.Context.Clock.UtcNow, [new ReportSection("defender", new LocalizedText("t"), [new ReportItem("defender.realtime", new LocalizedText("rt"), ReportStatus.Bad)])]));
}
