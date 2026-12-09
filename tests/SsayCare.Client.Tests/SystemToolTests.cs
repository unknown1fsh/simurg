using System.Text.Json.Nodes;
using SsayCare.Client.Monitoring;
using SsayCare.Client.Repair;
using SsayCare.Client.Rules;
using SsayCare.Client.Tools;
using SsayCare.Core.Registry;
using SsayCare.Rules;
using SsayCare.Testing;

namespace SsayCare.Client.Tests;

public sealed class SystemToolTests : IDisposable
{
    private const string Origin = "https://news.example:443,*";
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Passwords_have_the_length_and_every_chosen_kind_of_character()
    {
        for (var i = 0; i < 200; i++)
        {
            var password = PasswordGenerator.Generate(new PasswordOptions(8));

            password.Should().HaveLength(8).And.MatchRegex("[a-z]").And.MatchRegex("[A-Z]").And.MatchRegex("[0-9]").And.MatchRegex("[^a-zA-Z0-9]").And.NotMatchRegex("[0O1lI]");
        }

        PasswordGenerator.Generate(new PasswordOptions(64, Upper: false, Digits: false, Symbols: false)).Should().MatchRegex("^[a-z]{64}$");
        PasswordGenerator.EntropyBits(new PasswordOptions(20, Upper: false, Digits: false, Symbols: false, AvoidAmbiguous: false)).Should().Be(94);
        var tooShort = () => PasswordGenerator.Generate(new PasswordOptions(4));
        tooShort.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Blocking_a_site_changes_only_its_setting_and_keeps_a_backup()
    {
        var file = Preferences();
        var original = File.ReadAllText(file);
        var notifications = Notifications(running: false);

        var site = notifications.List().Should().ContainSingle("blocked sites are not listed").Subject;
        site.Site.Should().Be("https://news.example:443");
        notifications.BlockSite(site).Should().Be(BlockOutcome.Blocked);

        var expected = JsonNode.Parse(original)!;
        expected["profile"]!["content_settings"]!["exceptions"]!["notifications"]![Origin]!["setting"] = 2;
        JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(file)), expected).Should().BeTrue();
        File.ReadAllText(file + ".simurg.bak").Should().Be(original);
        notifications.List().Should().BeEmpty();
    }

    [Fact]
    public void Nothing_is_written_while_the_browser_runs()
    {
        var file = Preferences();
        var original = File.ReadAllText(file);
        var notifications = Notifications(running: true);

        notifications.BlockSite(notifications.List().Single()).Should().Be(BlockOutcome.BrowserRunning);

        File.ReadAllText(file).Should().Be(original);
        Directory.GetFiles(Path.GetDirectoryName(file)!).Should().ContainSingle();
    }

    [Fact]
    public void The_change_guard_reports_additions_and_changes_after_the_first_look()
    {
        var registry = new InMemoryRegistry();
        var run = new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run");
        var hijack = new RegistryKeyPath(RegistryRoot.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe");
        registry.SetValue(new RegistryValuePath(run, "Known"), RegistryValue.FromString(@"C:\known.exe"));
        var startup = Directory.CreateDirectory(_temp.Combine("startup")).FullName;
        var guard = new ChangeGuard(registry, [startup]);

        guard.Observe().Should().BeEmpty("the first look is the baseline");
        registry.SetValue(new RegistryValuePath(run, "Known"), RegistryValue.FromString(@"C:\other.exe"));
        registry.SetValue(new RegistryValuePath(hijack, "Debugger"), RegistryValue.FromString(@"C:\evil.exe"));
        _temp.CreateFile(@"startup\New.lnk");
        var writes = registry.WriteCount;

        guard.Observe().Select(static c => (c.Area, c.Name)).Should().BeEquivalentTo(
            [(GuardArea.Startup, "Known"), (GuardArea.Startup, "New"), (GuardArea.ProgramRedirect, "taskmgr.exe")]);
        guard.Observe().Should().BeEmpty("each change is reported once");
        registry.DeleteValue(new RegistryValuePath(run, "Known"));
        guard.Observe().Should().BeEmpty("removals are not reported");
        registry.WriteCount.Should().Be(writes + 1, "the guard only reads");

        guard.Reset();
        registry.SetValue(new RegistryValuePath(run, "Later"), RegistryValue.FromString(@"C:\later.exe"));
        guard.Observe().Should().BeEmpty("changes made while the guard was off are the new baseline");
    }

    [Fact]
    public async Task The_power_timer_uses_the_system_shutdown_tool_and_can_be_cancelled()
    {
        var runner = new FakeRunner();
        var timer = new PowerTimer(runner, @"C:\Windows\System32");

        await timer.StartAsync(PowerTimerAction.Restart, 5, "note", CancellationToken.None);
        await timer.CancelAsync(CancellationToken.None);
        var immediate = () => timer.StartAsync(PowerTimerAction.ShutDown, 0, "note", CancellationToken.None);

        runner.Runs.Should().OnlyContain(static r => r.Exe == @"C:\Windows\System32\shutdown.exe");
        runner.Runs[0].Args.Should().Equal("/r", "/t", "300", "/c", "note");
        runner.Runs[1].Args.Should().Equal("/a");
        await immediate.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task The_timeline_merges_power_events_recent_files_and_usb_devices()
    {
        var registry = new InMemoryRegistry();
        registry.SetValue(
            new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Enum\USBSTOR\Disk&Ven_X\123"), "FriendlyName"),
            RegistryValue.FromString("X Flash"));
        _temp.CreateFile(@"recent\plan.docx.lnk");
        var runner = new FakeRunner
        {
            Output = [Event(41, "2026-01-02T03:04:05.0000000Z") + Event(12, "2026-01-01T03:04:05.0000000Z"), "not xml"],
        };

        var activities = await new ActivityTimeline(runner, @"C:\Windows\System32", _temp.Combine("recent"), registry).ReadAsync(CancellationToken.None);

        activities.Select(static a => (a.Kind, a.Subject)).Should().Equal((ActivityKind.RecentFile, "plan.docx"), (ActivityKind.Unexpected, null), (ActivityKind.Started, null), (ActivityKind.UsbStorage, "X Flash"));
        activities[1].When.Should().Be(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
    }

    [Fact]
    public async Task This_pcs_event_log_can_be_read_without_elevation()
    {
        var activities = await ActivityTimeline.ForThisUser().ReadAsync(CancellationToken.None);

        // Koleksiyon doğrudan denetlenmez: hata iletisi geliştiricinin dosya adlarını dökerdi.
        activities.Any(static a => a.Kind == ActivityKind.Started).Should().BeTrue();
    }

    [Fact]
    public void Windows_11_is_named_by_build_and_a_key_is_never_invented()
    {
        SystemDetails.ProductName("Windows 10 Pro", 26100).Should().Be("Windows 11 Pro");
        SystemDetails.ProductName("Windows 10 Pro", 19045).Should().Be("Windows 10 Pro");
        SystemDetails.DecodeProductKey(new byte[164]).Should().BeNull();
        SystemDetails.DecodeProductKey([1, 2, 3]).Should().BeNull();
        SystemDetails.Read().Should().OnlyContain(static d => d.Value.Length > 0);
    }

    [Fact]
    public void Exclusions_cover_a_folder_and_its_content_but_not_its_neighbours()
    {
        var exclusions = CleaningExclusions.Parse("C:\\Keep\\\r\nrelative\\path\n\nD:\\file.tmp");

        exclusions.Paths.Should().Equal(@"C:\Keep", @"D:\file.tmp");
        exclusions.Contains(@"c:\keep\a\b.tmp").Should().BeTrue();
        exclusions.Contains(@"C:\Keep2\b.tmp").Should().BeFalse();
        exclusions.Contains(@"D:\FILE.tmp").Should().BeTrue();
    }

    [Fact]
    public void The_exclusion_store_adds_once_and_removes()
    {
        var store = new ExclusionsStore(_temp.Combine("data", "exclusions.txt"));

        store.Load().Should().BeEmpty();
        store.Add(@"C:\Keep");
        store.Add(@"c:\keep");
        store.Load().Should().ContainSingle();
        store.Remove(@"C:\KEEP");
        store.Load().Should().BeEmpty();
    }

    [Fact]
    public void Windows_processes_and_simurg_itself_are_never_closed()
    {
        var closer = new ProcessCloser();
        using var self = System.Diagnostics.Process.GetCurrentProcess();

        closer.Close(self.Id, self.ProcessName, force: true).Should().Be(CloseOutcome.Protected);
        closer.Close(self.Id, "another-name", force: true).Should().Be(CloseOutcome.Gone, "the process id was reused");
        closer.Close(4, "System", force: false).Should().Be(CloseOutcome.Protected);
    }

    private static string Event(int id, string time) =>
        $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><EventID>{id}</EventID><TimeCreated SystemTime='{time}'/></System></Event>";

    private string Preferences() => _temp.CreateFile(
        @"browser\Default\Preferences",
        """{"a":1.50,"name":"ğış","profile":{"content_settings":{"exceptions":{"notifications":{"https://news.example:443,*":{"last_modified":"133","setting":1},"https://quiet.example:443,*":{"setting":2}}}}}}""");

    private SiteNotifications Notifications(bool running) =>
        new([new ChromiumBrowser("Test", _temp.Combine("browser"), "test")], _ => running);

    private sealed class FakeRunner : ICommandRunner
    {
        public List<(string Exe, IReadOnlyList<string> Args)> Runs { get; } = [];

        public IReadOnlyList<string> Output { get; init; } = [];

        public Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, IProgress<string>? output, CancellationToken ct, System.Text.Encoding? outputEncoding = null)
        {
            Runs.Add((executable, arguments.ToList()));
            foreach (var line in Output)
            {
                output?.Report(line);
            }

            return Task.FromResult(0);
        }
    }
}
