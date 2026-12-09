using System.Xml.Linq;
using SsayCare.Client.Automation;
using SsayCare.Client.Repair;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;
using SsayCare.Rules;
using SsayCare.Testing;

namespace SsayCare.Client.Tests;

public sealed class AutomationTests : IDisposable
{
    private static readonly string[] ProfileActions = ["test.clean", "test.review-only", "test.moderate", "test.machine", "test.empty", "test.broken", "test.unknown"];

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task A_profile_applies_only_default_findings_of_low_risk_actions_and_reports_the_rest()
    {
        var engine = new ProfileEngine(
            [
                Builders.Descriptor("test.clean"),
                Builders.Descriptor("test.review-only", risk: RiskLevel.Low),
                Builders.Descriptor("test.moderate", risk: RiskLevel.Moderate, requiresRestorePoint: true),
                Builders.Descriptor("test.machine", scope: ActionScope.Machine),
                Builders.Descriptor("test.empty"),
                Builders.Descriptor("test.broken"),
            ]);
        var profile = new MaintenanceProfile("p", "P", [.. ProfileActions.Select(static a => new ActionId(a))]);

        var result = await new ProfileRunner(engine).RunAsync(profile, null, CancellationToken.None);

        result.Items.Select(static i => i.Outcome).Should().Equal(
            ProfileItemOutcome.Applied,
            ProfileItemOutcome.NeedsReview,
            ProfileItemOutcome.NeedsReview,
            ProfileItemOutcome.NeedsAdministrator,
            ProfileItemOutcome.NothingFound,
            ProfileItemOutcome.Failed,
            ProfileItemOutcome.Unsupported);
        engine.Applied.Should().ContainSingle().Which.Selection.Select(static f => f.Value).Should().Equal("default");
        engine.Applied[0].Options.AcknowledgeIrreversible.Should().BeFalse("a profile never gives consent on the user's behalf");
        engine.Analyzed.Should().NotContain(new ActionId("test.moderate"), "actions above Low are not even analyzed");
        result.BytesFreed.Should().Be(100);
        result.Items[0].Findings.Should().Be(1, "the non-default finding is left for review");
        result.Items[5].ErrorCode.Should().Be("engine.failed");
        result.HasFailures.Should().BeTrue();
    }

    [Fact]
    public void The_store_merges_imported_profiles_and_ignores_a_corrupt_file()
    {
        var store = new ProfileStore(_temp.Combine("profiles.json"));
        var file = _temp.CreateFile("in.json", """{"version":1,"profiles":[{"id":"mine","name":"Mine","actions":["cleaning.apps"]}]}""");

        store.Import(file).Should().Be(1);
        store.Import(file).Should().Be(1);

        store.LoadCustom().Should().ContainSingle();
        store.All().Should().HaveCount(MaintenanceProfiles.BuiltIn.Count + 1);
        store.Find("MINE")!.Name.Should().Be("Mine");

        File.WriteAllText(_temp.Combine("profiles.json"), "{ broken");
        store.All().Should().HaveCount(MaintenanceProfiles.BuiltIn.Count);
    }

    [Theory]
    [InlineData(ScheduleTrigger.Weekly, "CalendarTrigger")]
    [InlineData(ScheduleTrigger.Logon, "LogonTrigger")]
    [InlineData(ScheduleTrigger.Idle, "IdleTrigger")]
    [InlineData(ScheduleTrigger.Daily, "ScheduleByDay")]
    [InlineData(ScheduleTrigger.Monthly, "ScheduleByMonth")]
    public void The_task_runs_quick_clean_as_the_user_with_least_privilege(ScheduleTrigger trigger, string element)
    {
        var xml = ScheduledMaintenance.BuildXml(new ScheduleOptions(trigger, DayOfWeek.Friday, 21), "S-1-5-21-1-2-3-1001", @"C:\Program Files\Simurg\scc.exe", new DateTime(2026, 12, 1, 9, 0, 0));
        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        doc.Descendants(ns + element).Should().ContainSingle();
        doc.Descendants(ns + "RunLevel").Single().Value.Should().Be("LeastPrivilege");
        doc.Descendants(ns + "UserId").First().Value.Should().Be("S-1-5-21-1-2-3-1001");
        doc.Descendants(ns + "Command").Single().Value.Should().Be(@"C:\Program Files\Simurg\scc.exe");
        doc.Descendants(ns + "Arguments").Single().Value.Should().Be("quick-clean --scheduled");
        doc.Descendants(ns + "DisallowStartIfOnBatteries").Single().Value.Should().Be("true");
        if (trigger == ScheduleTrigger.Weekly)
        {
            doc.Descendants(ns + "Friday").Should().ContainSingle();
            doc.Descendants(ns + "StartBoundary").Single().Value.Should().Be("2026-12-01T21:00:00");
        }
    }

    [Fact]
    public void A_missed_run_never_shuts_the_pc_down_later()
    {
        var doc = XDocument.Parse(ScheduledMaintenance.BuildXml(new ScheduleOptions(ScheduleTrigger.Monthly, ShutDownAfter: true), "S-1-5-21-1", @"C:\scc.exe", DateTime.Now));
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        doc.Descendants(ns + "Arguments").Single().Value.Should().Be("quick-clean --scheduled --shutdown");
        doc.Descendants(ns + "StartWhenAvailable").Single().Value.Should().Be("false");
        doc.Descendants(ns + "Months").Single().Elements().Should().HaveCount(12);
    }

    [Fact]
    public void A_relative_cli_path_or_invalid_hour_is_refused()
    {
        var relative = () => ScheduledMaintenance.BuildXml(new ScheduleOptions(ScheduleTrigger.Logon), "S-1-5-21-1", "scc.exe", DateTime.Now);
        var hour = () => ScheduledMaintenance.BuildXml(new ScheduleOptions(ScheduleTrigger.Weekly, Hour: 24), "S-1-5-21-1", @"C:\scc.exe", DateTime.Now);

        relative.Should().Throw<ArgumentException>();
        hour.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task Schtasks_is_called_from_the_system_directory_with_the_fixed_task_name()
    {
        var runner = new RecordingRunner();
        var scheduler = new ScheduledMaintenance(runner, @"C:\Windows\System32", @"C:\App\scc.exe");

        await scheduler.ScheduleAsync(new ScheduleOptions(ScheduleTrigger.Idle), CancellationToken.None);
        await scheduler.RemoveAsync(CancellationToken.None);
        (await scheduler.IsScheduledAsync(CancellationToken.None)).Should().BeTrue();

        runner.Runs.Should().OnlyContain(static r => r.Exe == @"C:\Windows\System32\schtasks.exe");
        runner.Runs[0].Args.Should().StartWith(["/Create", "/TN", ScheduledMaintenance.TaskName, "/XML"]);
        File.Exists(runner.Runs[0].Args[4]).Should().BeFalse("the temporary XML is deleted");
        runner.Runs[1].Args.Should().Equal("/Delete", "/TN", ScheduledMaintenance.TaskName, "/F");
    }

    private sealed class RecordingRunner : ICommandRunner
    {
        public List<(string Exe, IReadOnlyList<string> Args)> Runs { get; } = [];

        public Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, IProgress<string>? output, CancellationToken ct, System.Text.Encoding? outputEncoding = null)
        {
            Runs.Add((executable, arguments.ToList()));
            return Task.FromResult(0);
        }
    }

    private sealed class ProfileEngine(IReadOnlyList<ActionDescriptor> catalog) : IEngineGateway
    {
        public List<ActionId> Analyzed { get; } = [];

        public List<ApplyCommand> Applied { get; } = [];

        public EngineConnectionState State => EngineConnectionState.Connected;

        public HelloResult? Session { get; } = new(4, "1", "PC\\user", false);

        public event EventHandler? StateChanged
        {
            add { }
            remove { }
        }

        public Task<TResult> SendAsync<TResult>(IpcCommand command, IProgress<ActionProgress>? progress, CancellationToken ct)
            where TResult : IpcResult
        {
            IpcResult result;
            switch (command)
            {
                case GetCatalogCommand:
                    result = new CatalogResult(catalog);
                    break;
                case AnalyzeCommand analyze when analyze.Action.Value == "test.broken":
                    throw new EngineCommandException("engine.failed", "boom");
                case AnalyzeCommand analyze:
                    Analyzed.Add(analyze.Action);
                    var findings = analyze.Action.Value switch
                    {
                        "test.empty" => [],
                        "test.review-only" => [Finding("optional", false)],
                        _ => new List<Finding> { Finding("default", true), Finding("optional", false) },
                    };
                    result = new AnalyzeResult(new AnalysisResult(AnalysisId.New(), analyze.Action, DateTimeOffset.UnixEpoch, findings, []));
                    break;
                case ApplyCommand apply:
                    Applied.Add(apply);
                    result = new ApplyCommandResult(new ApplyResult(ChangesetId.New(), [new ItemOutcome(apply.Selection[0], ItemStatus.Applied, "t", BytesFreed: 100)]), null);
                    break;
                default:
                    throw new NotSupportedException(command.GetType().Name);
            }

            return Task.FromResult((TResult)result);
        }

        private static Finding Finding(string id, bool selected) =>
            new(new FindingId(id), new LocalizedText("t"), new LocalizedText("w"), RiskLevel.Safe, new BytesGain(100, Certainty.Measured), [], selected);
    }
}
