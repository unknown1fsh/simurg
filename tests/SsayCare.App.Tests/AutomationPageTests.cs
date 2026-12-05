using SsayCare.App.Services;
using SsayCare.App.ViewModels;
using SsayCare.Client;
using SsayCare.Client.Automation;
using SsayCare.Client.Repair;
using SsayCare.Core.Actions;
using SsayCare.Ipc.Protocol;
using SsayCare.Rules;
using SsayCare.Testing;

namespace SsayCare.App.Tests;

public sealed class AutomationPageTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Built_in_profiles_are_listed_and_a_declined_run_sends_nothing()
    {
        var engine = new CountingEngine();
        var vm = Page(engine, confirm: false, out _);

        await vm.OnShownAsync();
        await vm.RunProfileCommand.ExecuteAsync(vm.Profiles[0]);

        vm.ErrorText.Should().BeNull();
        vm.Profiles.Should().HaveCount(MaintenanceProfiles.BuiltIn.Count);
        vm.Profiles[0].Name.Should().NotBe("profile.safe", "built-in names are translated");
        engine.Sent.Should().Be(0);
        vm.ScheduleText.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Saving_the_schedule_calls_task_scheduler_with_the_chosen_trigger()
    {
        var vm = Page(new CountingEngine(), confirm: true, out var runner);
        vm.Trigger = ScheduleTrigger.Logon;

        await vm.ScheduleCommand.ExecuteAsync(null);

        vm.ErrorText.Should().BeNull();
        vm.IsWeekly.Should().BeFalse();
        runner.Arguments.Should().Contain(static a => a.Contains("/Create"));
        runner.Arguments.Should().Contain(static a => a.Contains("/Query"));
    }

    private AutomationViewModel Page(CountingEngine engine, bool confirm, out RecordingRunner runner)
    {
        runner = new RecordingRunner();
        return new AutomationViewModel(
            new ProfileStore(_temp.Combine("profiles.json")),
            new ProfileRunner(engine),
            new ScheduledMaintenance(runner, @"C:\Windows\System32", @"C:\App\scc.exe"),
            new Dialogs(confirm));
    }

    private sealed class Dialogs(bool confirm) : IDialogService
    {
        public bool Confirm(string message) => confirm;
    }

    private sealed class RecordingRunner : ICommandRunner
    {
        public List<string> Arguments { get; } = [];

        public Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, IProgress<string>? output, CancellationToken ct, System.Text.Encoding? outputEncoding = null)
        {
            Arguments.Add(string.Join(' ', arguments));
            return Task.FromResult(0);
        }
    }

    private sealed class CountingEngine : IEngineGateway
    {
        public int Sent { get; private set; }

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
            Sent++;
            throw new NotSupportedException(command.GetType().Name);
        }
    }
}
