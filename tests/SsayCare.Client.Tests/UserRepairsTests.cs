using SsayCare.Client.Repair;

namespace SsayCare.Client.Tests;

public sealed class UserRepairsTests
{
    [Theory]
    [InlineData(UserRepair.DnsFlush, "ipconfig.exe", "/flushdns")]
    [InlineData(UserRepair.IconCache, "ie4uinit.exe", "-show")]
    [InlineData(UserRepair.StoreReset, "wsreset.exe", "-i")]
    public async Task Each_repair_runs_a_fixed_system32_command(UserRepair repair, string exe, string argument)
    {
        var runner = new RecordingRunner();

        await new UserRepairs(runner, @"C:\Windows\System32").RunAsync(repair, null, CancellationToken.None);

        runner.Runs.Should().ContainSingle().Which.Should().Be((@"C:\Windows\System32\" + exe, argument));
    }

    [Fact]
    public async Task The_runner_refuses_relative_executables()
    {
        var act = () => new ProcessCommandRunner().RunAsync("ipconfig.exe", [], null, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    private sealed class RecordingRunner : ICommandRunner
    {
        public List<(string, string)> Runs { get; } = [];

        public Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, IProgress<string>? output, CancellationToken ct, System.Text.Encoding? outputEncoding = null)
        {
            Runs.Add((executable, string.Join(' ', arguments)));
            return Task.FromResult(0);
        }
    }
}
