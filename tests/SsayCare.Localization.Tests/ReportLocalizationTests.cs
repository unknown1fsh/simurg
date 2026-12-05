using System.Globalization;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Reports;
using SsayCare.Modules.Monitoring;
using SsayCare.Modules.Privacy;
using SsayCare.Modules.Security;
using SsayCare.Modules.Updates;
using SsayCare.Testing;

namespace SsayCare.Localization.Tests;

/// <summary>
/// Raporların üretebildiği her başlık, ayrıntı ve öneri anahtarı TR ve EN'de bulunmalıdır. Anahtarlar koddan değil,
/// raporları iyi / kötü / okunamayan senaryolarda gerçekten üreterek toplanır.
/// </summary>
public sealed class ReportLocalizationTests
{
    private const string SystemPolicies = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    public static TheoryData<string> Cultures() => ["en", "tr"];

    [Theory]
    [MemberData(nameof(Cultures))]
    public async Task Every_report_text_is_translated(string culture)
    {
        var keys = new List<string>();
        foreach (var (registry, files, probe, signatures) in Scenarios())
        {
            foreach (var provider in SecurityModule.Reports.Concat(PrivacyModule.Reports))
            {
                keys.Add(provider.Descriptor.Title.Key);
                keys.Add(provider.Descriptor.Description.Key);
                var report = await provider.GenerateAsync(Environment(registry, files, probe, signatures), CancellationToken.None);
                keys.AddRange(report.Sections.SelectMany(static s => s.Items
                    .SelectMany(static i => new[] { i.Title.Key, i.Detail?.Key, i.Remedy?.Key })
                    .Append(s.Title.Key))
                    .OfType<string>());
            }
        }

        var info = new CultureInfo(culture);
        keys.Distinct().Where(k => !Loc.Has(k, culture == "en" ? CultureInfo.InvariantCulture : info)).Should().BeEmpty();
        keys.Should().Contain(["security.detail.uac.never-notify", "security.detail.tpm.old", "security.detail.startup.entry.FileNotFound", "privacy.browser.policy.extensions"]);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public async Task Every_hardware_inventory_and_live_monitoring_text_is_translated(string culture)
    {
        HardwareInventory[] scenarios =
        [
            new(null, null, null, null, null, null),
            new(
                [new ProcessorInfo("CPU", 8, 16, 4000)],
                [new GpuInfo("GPU", "1.0", Now)],
                [new MemoryModuleInfo(1L << 30, 3200, "M", "P", "A1")],
                new BoardInfo("B", "P", "V", "1", Now),
                [new PhysicalDiskInfo("S", 1, DiskMedia.Ssd, "NVMe"), new PhysicalDiskInfo("H", 1, DiskMedia.Hdd, null), new PhysicalDiskInfo("U", 1, DiskMedia.Unknown, null)],
                []),
            new(null, null, null, null, null, [new BatteryInfo("B", 100, 90), new BatteryInfo("B", 100, 10), new BatteryInfo(null, null, null)]),
        ];
        var keys = new List<string>();
        foreach (var inventory in scenarios)
        {
            var provider = MonitoringModule.Reports.Single();
            keys.Add(provider.Descriptor.Title.Key);
            keys.Add(provider.Descriptor.Description.Key);
            var environment = Environment(new InMemoryRegistry(), new InMemoryFileSystem(), new FakeSecurityProbe(), new FakeSignatureVerifier()) with
            {
                Probes = new SystemProbes(new FakeSignatureVerifier(), new FakeSecurityProbe(), Hardware: new FixedInventory(inventory)),
            };
            var report = await provider.GenerateAsync(environment, CancellationToken.None);
            keys.AddRange(report.Sections.SelectMany(static s => s.Items
                .SelectMany(static i => new[] { i.Title.Key, i.Detail?.Key, i.Remedy?.Key })
                .Append(s.Title.Key))
                .OfType<string>());
        }

        // Canlı sayfa, tray uyarıları ve ayarlar (sayfa modelleri bu test projesine bağlı değil; anahtarlar sabittir).
        keys.AddRange(
        [
            "monitoring.tab.live", "monitoring.tab.inventory", "monitoring.live.memory.value", "monitoring.live.network.value",
            "monitoring.live.measuring", "monitoring.alert.cpu", "monitoring.alert.memory", "settings.alerts.note",
        ]);

        var info = new CultureInfo(culture);
        keys.Distinct().Where(k => !Loc.Has(k, culture == "en" ? CultureInfo.InvariantCulture : info)).Should().BeEmpty();
        keys.Should().Contain(["monitoring.detail.battery.worn", "monitoring.remedy.battery", "monitoring.detail.disk.unknown", "monitoring.detail.unreadable"]);
    }

    [Theory]
    [MemberData(nameof(Cultures))]
    public async Task Every_update_report_and_driver_text_is_translated(string culture)
    {
        FakeUpdateStatusProbe[] scenarios =
        [
            new(),
            new() { Pending = [], History = [], RebootPending = false, VideoDrivers = [] },
            new()
            {
                Pending = [new AvailableUpdate("id", 1, "KB1", null, null, null, null, true)],
                History = [new UpdateHistoryEntry("KB2", Now.AddDays(-1), UpdateOperationResult.Failed, 1)],
                RebootPending = true,
                VideoDrivers = [new VideoDriver("GPU", "Maker", "1.0", Now), new VideoDriver("GPU", null, null, null)],
            },
        ];
        var keys = new List<string>();
        foreach (var probe in scenarios)
        {
            foreach (var provider in UpdatesModule.Reports)
            {
                keys.Add(provider.Descriptor.Title.Key);
                keys.Add(provider.Descriptor.Description.Key);
                var environment = Environment(new InMemoryRegistry(), new InMemoryFileSystem(), new FakeSecurityProbe(), new FakeSignatureVerifier()) with
                {
                    Probes = new SystemProbes(new FakeSignatureVerifier(), new FakeSecurityProbe(), probe),
                };
                var report = await provider.GenerateAsync(environment, CancellationToken.None);
                keys.AddRange(report.Sections.SelectMany(static s => s.Items
                    .SelectMany(static i => new[] { i.Title.Key, i.Detail?.Key, i.Remedy?.Key })
                    .Append(s.Title.Key))
                    .OfType<string>());
            }
        }

        keys.AddRange(UpdatesModule.Providers.SelectMany(static p => new[] { p.Descriptor.Title.Key, p.Descriptor.Description.Key }));
        keys.AddRange(typeof(UpdatesModule).Assembly.GetType("SsayCare.Modules.Updates.UpdatesText")!
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(static f => f.IsLiteral)
            .Select(static f => (string)f.GetRawConstantValue()!));

        var info = new CultureInfo(culture);
        keys.Distinct().Where(k => !Loc.Has(k, culture == "en" ? CultureInfo.InvariantCulture : info)).Should().BeEmpty();
        keys.Should().Contain(["updates.detail.failures.count", "updates.detail.gpu.version-undated", "updates.section.pending"]);
    }

    private static IEnumerable<(InMemoryRegistry, InMemoryFileSystem, FakeSecurityProbe, FakeSignatureVerifier)> Scenarios()
    {
        // Hiçbir şey okunamıyor.
        yield return (new InMemoryRegistry(), new InMemoryFileSystem(), new FakeSecurityProbe(), new FakeSignatureVerifier());

        // Sağlam bilgisayar.
        var good = new InMemoryRegistry();
        SetDWord(good, SystemPolicies, "EnableLUA", 1);
        SetDWord(good, SystemPolicies, "ConsentPromptBehaviorAdmin", 5);
        SetDWord(good, SystemPolicies, "PromptOnSecureDesktop", 1);
        SetDWord(good, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 1);
        foreach (var profile in new[] { "DomainProfile", "StandardProfile", "PublicProfile" })
        {
            SetDWord(good, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + profile, "EnableFirewall", 1);
        }

        var goodFiles = new InMemoryFileSystem();
        var goodSignatures = new FakeSignatureVerifier();
        AddRun(good, goodFiles, goodSignatures, "Signed", @"C:\Apps\signed.exe", SignatureState.Valid);
        yield return (good, goodFiles, new FakeSecurityProbe
        {
            Defender = new DefenderStatus(true, true, Now.AddHours(-2), true, "Normal"),
            Antivirus = [new AntivirusProduct("Windows Defender", true, true)],
            Tpm = new TpmStatus(true, true, true, "2.0"),
            DeviceGuard = new DeviceGuardStatus(true, true),
            Encryption = [new VolumeEncryption("C:", true, EncryptionProtection.On)],
            Administrators = [@"PC\owner"],
            Ports = [new ListeningPort(PortProtocol.Tcp, "0.0.0.0", 445, 4, "System")],
        }, goodSignatures);

        // Zayıf bilgisayar: her alan kötü durumda.
        foreach (var variant in Enumerable.Range(0, 3))
        {
            var bad = new InMemoryRegistry();
            SetDWord(bad, SystemPolicies, "EnableLUA", variant == 0 ? 0u : 1u);
            SetDWord(bad, SystemPolicies, "ConsentPromptBehaviorAdmin", variant == 1 ? 0u : 5u);
            SetDWord(bad, SystemPolicies, "PromptOnSecureDesktop", 0);
            SetDWord(bad, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0);
            SetDWord(bad, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled", 0);
            foreach (var profile in new[] { "DomainProfile", "StandardProfile", "PublicProfile" })
            {
                SetDWord(bad, @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\" + profile, "EnableFirewall", 0);
            }

            SetString(bad, RegistryRoot.LocalMachine, @"Software\Policies\Google\Chrome", "HomepageLocation", "http://a.example");
            SetString(bad, RegistryRoot.LocalMachine, @"Software\Policies\Google\Chrome\RestoreOnStartupURLs", "1", "http://a.example");
            SetString(bad, RegistryRoot.LocalMachine, @"Software\Policies\Google\Chrome", "DefaultSearchProviderSearchURL", "http://a.example/?q={searchTerms}");
            SetString(bad, RegistryRoot.LocalMachine, @"Software\Policies\Google\Chrome\ExtensionInstallForcelist", "1", "abc;https://a.example");
            UseCamera(bad, Now.AddDays(-1), variant == 2 ? null : Now.AddDays(-1).AddMinutes(1));
            SetString(bad, RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "Value", "Deny");

            var files = new InMemoryFileSystem();
            var signatures = new FakeSignatureVerifier();
            AddRun(bad, files, signatures, "Unsigned", @"C:\Apps\unsigned.exe", SignatureState.NotSigned);
            AddRun(bad, files, signatures, "Broken", @"C:\Apps\broken.exe", SignatureState.Invalid);
            AddRun(bad, files, signatures, "Gone", @"C:\Apps\gone.exe", null);
            yield return (bad, files, new FakeSecurityProbe
            {
                Defender = variant == 2
                    ? new DefenderStatus(true, false, Now.AddDays(-30), false, "Passive mode")
                    : new DefenderStatus(true, false, Now.AddDays(-30), false, "Normal"),
                Antivirus = variant switch
                {
                    0 => [new AntivirusProduct("Contoso AV", false, true)],
                    1 => [new AntivirusProduct("Contoso AV", true, false)],
                    _ => [],
                },
                Tpm = variant switch
                {
                    0 => new TpmStatus(false, false, false, null),
                    1 => new TpmStatus(true, false, false, "2.0"),
                    _ => new TpmStatus(true, true, true, "1.2"),
                },
                DeviceGuard = new DeviceGuardStatus(false, false),
                Encryption = variant == 2
                    ? []
                    : [new VolumeEncryption("C:", true, EncryptionProtection.Off), new VolumeEncryption("D:", false, EncryptionProtection.Unknown)],
                Administrators = [@"PC\owner", @"PC\other"],
                Ports = [new ListeningPort(PortProtocol.Tcp, "0.0.0.0", 3389, 1000, "svchost"), new ListeningPort(PortProtocol.Udp, "0.0.0.0", 5353, 2000, "svchost")],
            }, signatures);
        }
    }

    private static ReportEnvironment Environment(InMemoryRegistry registry, InMemoryFileSystem files, FakeSecurityProbe probe, FakeSignatureVerifier signatures) =>
        new(
            new AnalysisContext(files, registry, TestOs.Win11Pro24H2, new FakeClock(Now), TestOs.StandardUser),
            new UserFolders(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming"),
            new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
            new SystemProbes(signatures, probe));

    private static void AddRun(InMemoryRegistry registry, InMemoryFileSystem files, FakeSignatureVerifier signatures, string name, string exe, SignatureState? state)
    {
        SetString(registry, RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", name, $"\"{exe}\"");
        if (state is { } s)
        {
            files.AddFile(exe, 10);
            signatures.States[exe] = s;
        }
    }

    private static void UseCamera(InMemoryRegistry registry, DateTimeOffset start, DateTimeOffset? stop)
    {
        var key = new RegistryKeyPath(RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam\App_abc");
        registry.SetValue(new RegistryValuePath(key, "LastUsedTimeStart"), RegistryValue.FromQWord((ulong)start.ToFileTime()));
        registry.SetValue(new RegistryValuePath(key, "LastUsedTimeStop"), RegistryValue.FromQWord((ulong)(stop?.ToFileTime() ?? 0)));
    }

    private static void SetDWord(InMemoryRegistry registry, string key, string name, uint value) =>
        registry.SetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, key), name), RegistryValue.FromDWord(value));

    private static void SetString(InMemoryRegistry registry, RegistryRoot root, string key, string name, string value) =>
        registry.SetValue(new RegistryValuePath(new RegistryKeyPath(root, key), name), RegistryValue.FromString(value));

    private sealed class FixedInventory(HardwareInventory inventory) : IHardwareInventoryProbe
    {
        public HardwareInventory Read() => inventory;
    }
}
