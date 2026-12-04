using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Core.Reports;
using SsayCare.Testing;

namespace SsayCare.Modules.Security.Tests;

public sealed class SecurityStatusReportTests
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly InMemoryRegistry _registry = new();
    private readonly InMemoryFileSystem _files = new();
    private readonly FakeSecurityProbe _probe = new();
    private readonly FakeSignatureVerifier _signatures = new();
    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task A_hardened_pc_has_no_warnings_and_the_report_changes_nothing()
    {
        Harden();
        var before = _registry.Snapshot();

        var report = await GenerateAsync();

        report.Status.Should().BeOneOf(ReportStatus.Good, ReportStatus.Info);
        report.Sections.Select(static s => s.Key).Should().Equal("antivirus", "firewall", "account", "device", "startup", "network");
        _registry.Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Realtime_protection_off_is_bad_and_links_to_windows_security()
    {
        Harden();
        _probe.Defender = _probe.Defender! with { RealTimeProtectionEnabled = false };

        var item = Find(await GenerateAsync(), "antivirus", "defender.realtime");

        item.Status.Should().Be(ReportStatus.Bad);
        item.RemedyUri.Should().Be("windowsdefender://threatsettings");
    }

    [Fact]
    public async Task Passive_defender_is_fine_when_another_antivirus_protects_and_bad_when_none_does()
    {
        Harden();
        _probe.Defender = _probe.Defender! with { RunningMode = "Passive mode" };
        _probe.Antivirus = [new AntivirusProduct("Contoso AV", Enabled: true, UpToDate: true)];
        Find(await GenerateAsync(), "antivirus", "defender").Status.Should().Be(ReportStatus.Info);

        _probe.Antivirus = [new AntivirusProduct("Contoso AV", Enabled: false, UpToDate: true)];
        Find(await GenerateAsync(), "antivirus", "defender").Status.Should().Be(ReportStatus.Bad);
    }

    [Fact]
    public async Task Stale_definitions_are_a_warning()
    {
        Harden();
        _probe.Defender = _probe.Defender! with { SignatureLastUpdated = _clock.UtcNow.AddDays(-10) };

        Find(await GenerateAsync(), "antivirus", "defender.signatures").Status.Should().Be(ReportStatus.Warning);
    }

    [Fact]
    public async Task Firewall_policy_overrides_the_local_profile_value()
    {
        Harden();
        SetDWord(@"SOFTWARE\Policies\Microsoft\WindowsFirewall\PublicProfile", "EnableFirewall", 0);

        var report = await GenerateAsync();

        Find(report, "firewall", "firewall.public").Status.Should().Be(ReportStatus.Bad);
        Find(report, "firewall", "firewall.private").Status.Should().Be(ReportStatus.Good);
    }

    [Fact]
    public async Task Unreadable_information_is_unknown_never_bad()
    {
        var report = await GenerateAsync();

        Find(report, "device", "tpm").Status.Should().Be(ReportStatus.Unknown);
        Find(report, "device", "memory-integrity").Status.Should().Be(ReportStatus.Unknown);
        Find(report, "network", "ports").Status.Should().Be(ReportStatus.Unknown);
        Find(report, "firewall", "firewall.public").Status.Should().Be(ReportStatus.Unknown);
    }

    [Fact]
    public async Task Enabled_unsigned_or_missing_startup_items_are_listed_and_disabled_ones_are_not()
    {
        Harden();
        SetUserRun("Unsigned", @"C:\Apps\unsigned.exe", SignatureState.NotSigned);
        SetUserRun("Gone", @"C:\Apps\gone.exe", null);
        SetUserRun("Off", @"C:\Apps\off.exe", SignatureState.NotSigned);
        _registry.SetValue(
            new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"), "Off"),
            RegistryValue.FromBinary([3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]));

        var items = (await GenerateAsync()).Sections.Single(static s => s.Key == "startup").Items;

        items.Should().HaveCount(2).And.OnlyContain(static i => i.Status == ReportStatus.Warning);
        items.Select(static i => i.Detail!.Args[0]).Should().BeEquivalentTo("Unsigned", "Gone");
    }

    [Fact]
    public async Task Only_network_reachable_tcp_listeners_are_listed_and_remote_desktop_is_a_warning()
    {
        Harden();
        _probe.Ports =
        [
            new ListeningPort(PortProtocol.Tcp, "0.0.0.0", 3389, 1000, "svchost"),
            new ListeningPort(PortProtocol.Tcp, "127.0.0.1", 5000, 2000, "dev"),
            new ListeningPort(PortProtocol.Udp, "0.0.0.0", 5353, 3000, "svchost"),
        ];

        var items = (await GenerateAsync()).Sections.Single(static s => s.Key == "network").Items;

        items.Should().HaveCount(2);
        items.Single(static i => i.Key == "ports.tcp").Status.Should().Be(ReportStatus.Warning);
        items.Single(static i => i.Key == "ports.udp").Detail!.Args.Should().Equal("1");
    }

    private void Harden()
    {
        _probe.Defender = new DefenderStatus(true, true, _clock.UtcNow.AddHours(-5), true, "Normal");
        _probe.Antivirus = [new AntivirusProduct("Windows Defender", true, true)];
        _probe.Tpm = new TpmStatus(true, true, true, "2.0");
        _probe.DeviceGuard = new DeviceGuardStatus(true, true);
        _probe.Encryption = [new VolumeEncryption("C:", true, EncryptionProtection.On)];
        _probe.Administrators = [@"PC\owner"];
        _probe.Ports = [];
        foreach (var profile in new[] { "DomainProfile", "StandardProfile", "PublicProfile" })
        {
            SetDWord(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + profile, "EnableFirewall", 1);
        }

        SetDWord(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 1);
        SetDWord(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin", 5);
        SetDWord(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "PromptOnSecureDesktop", 1);
        SetDWord(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 1);
    }

    private void SetDWord(string key, string name, uint value) =>
        _registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, key), name), RegistryValue.FromDWord(value));

    private void SetUserRun(string name, string exe, SignatureState? state)
    {
        _registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, Run), name), RegistryValue.FromString($"\"{exe}\" --background"));
        if (state is { } s)
        {
            _files.AddFile(exe, 10);
            _signatures.States[exe] = s;
        }
    }

    private Task<Report> GenerateAsync() =>
        SecurityModule.Reports.Single().GenerateAsync(
            new ReportEnvironment(
                new AnalysisContext(_files, _registry, TestOs.Win11Pro24H2, _clock, TestOs.StandardUser),
                new UserFolders(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming"),
                new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
                new SystemProbes(_signatures, _probe)),
            CancellationToken.None);

    private static ReportItem Find(Report report, string section, string key) =>
        report.Sections.Single(s => s.Key == section).Items.First(i => i.Key == key);
}
