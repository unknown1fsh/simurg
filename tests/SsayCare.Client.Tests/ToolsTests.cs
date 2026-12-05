using SsayCare.Client.Tools;
using SsayCare.Testing;

namespace SsayCare.Client.Tests;

public sealed class ToolsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void The_lock_finder_reports_the_process_holding_a_file_and_releases_nothing()
    {
        var path = _temp.CreateFile("locked.txt", "data");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var lockers = LockFinder.Find([path]);

            lockers.Should().Contain(p => p.ProcessId == Environment.ProcessId);
        }

        LockFinder.Find([path]).Should().NotContain(p => p.ProcessId == Environment.ProcessId);
        File.ReadAllText(path).Should().Be("data");
    }

    [Theory]
    [InlineData("relative.txt")]
    [InlineData("")]
    public void Relative_or_empty_paths_are_refused(string path)
    {
        var act = () => LockFinder.Find(path.Length == 0 ? [] : [path]);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void The_sandbox_launcher_only_starts_windows_own_executables()
    {
        var launcher = new SandboxLauncher(_temp.Path);

        launcher.IsAvailable.Should().BeFalse();
        launcher.Launch().Should().BeFalse();
        launcher.SandboxPath.Should().Be(Path.Combine(_temp.Path, "WindowsSandbox.exe"));
        launcher.FeaturesPath.Should().Be(Path.Combine(_temp.Path, "OptionalFeatures.exe"));
    }
}
