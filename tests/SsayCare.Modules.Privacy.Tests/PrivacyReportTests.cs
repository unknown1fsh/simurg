using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Reports;
using SsayCare.Testing;

namespace SsayCare.Modules.Privacy.Tests;

public sealed class PrivacyReportTests
{
    private const string ConsentStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private readonly InMemoryRegistry _registry = new();

    [Fact]
    public async Task Permission_audit_lists_apps_by_last_use_and_flags_current_use()
    {
        var earlier = new DateTimeOffset(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);
        var later = earlier.AddDays(10);
        Use("webcam", "Microsoft.WindowsCamera_8wekyb3d8bbwe", earlier, earlier.AddMinutes(5));
        Use("webcam", @"NonPackaged\C:#Program Files#Zoom#Zoom.exe", later, null);
        Use("microphone", "NeverUsed_abc", null, null);
        _registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, ConsentStore + @"\location"), "Value"), RegistryValue.FromString("Deny"));

        var report = await GenerateAsync(PrivacyModule.PermissionsReport);

        var webcam = report.Sections.Single(static s => s.Key == "webcam").Items.Where(static i => i.Key == "app").ToList();
        webcam.Should().HaveCount(2);
        webcam[0].Title.Args.Should().Equal(@"C:\Program Files\Zoom\Zoom.exe");
        webcam[0].Status.Should().Be(ReportStatus.Warning, "a stop time of zero means the app is using the camera now");
        webcam[0].RemedyUri.Should().Be("ms-settings:privacy-webcam");
        webcam[1].Title.Args.Should().Equal("Microsoft.WindowsCamera");
        LocalizedText.TryGetTime(webcam[1].Detail!.Args[0], out var last).Should().BeTrue();
        last.Should().Be(earlier.AddMinutes(5));
        report.Sections.Single(static s => s.Key == "microphone").Items.Should().Contain(static i => i.Status == ReportStatus.Good);
        report.Sections.Single(static s => s.Key == "location").Items[0].Detail!.Key.Should().Be("privacy.permissions.denied");
    }

    [Fact]
    public async Task Browser_policies_that_set_homepage_or_search_are_warnings()
    {
        _registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, @"Software\Policies\Google\Chrome"), "HomepageLocation"), RegistryValue.FromString("http://search.example"));
        _registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\Policies\Mozilla\Firefox\SearchEngines"), "Default"), RegistryValue.FromString("Example"));

        var report = await GenerateAsync(PrivacyModule.BrowserProtectionReport);

        report.Sections.Single(static s => s.Key == "chrome").Items.Should().ContainSingle().Which.Status.Should().Be(ReportStatus.Warning);
        report.Sections.Single(static s => s.Key == "firefox").Items.Single().Key.Should().Be("search");
        report.Sections.Single(static s => s.Key == "edge").Status.Should().Be(ReportStatus.Good);
    }

    private void Use(string capability, string app, DateTimeOffset? start, DateTimeOffset? stop)
    {
        var key = new RegistryKeyPath(RegistryRoot.CurrentUser, $@"{ConsentStore}\{capability}\{app}");
        _registry.SetValue(new RegistryValuePath(key, "Value"), RegistryValue.FromString("Allow"));
        _registry.SetValue(new RegistryValuePath(key, "LastUsedTimeStart"), RegistryValue.FromQWord((ulong)(start?.ToFileTime() ?? 0)));
        _registry.SetValue(new RegistryValuePath(key, "LastUsedTimeStop"), RegistryValue.FromQWord((ulong)(stop?.ToFileTime() ?? 0)));
    }

    private Task<Report> GenerateAsync(string id) =>
        PrivacyModule.Reports.Single(r => r.Descriptor.Id.Value == id).GenerateAsync(
            new ReportEnvironment(
                new AnalysisContext(new InMemoryFileSystem(), _registry, TestOs.Win11Pro24H2, new FakeClock(), TestOs.StandardUser),
                new UserFolders(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming"),
                new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
                new SystemProbes(new FakeSignatureVerifier(), new FakeSecurityProbe())),
            CancellationToken.None);
}
