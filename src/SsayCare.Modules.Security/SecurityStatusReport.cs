using System.Globalization;
using SsayCare.Core.Actions;
using SsayCare.Core.Inventory;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Reports;

namespace SsayCare.Modules.Security;

/// <summary>
/// Güvenlik durumu (ADR-0019 §5). Salt okumadır; hiçbir ayarı değiştirmez. Düzeltme yalnızca güçlendirme yönündedir ve
/// Windows'un kendi sayfasına yönlendirilir. Okunamayan bilgi <see cref="ReportStatus.Unknown"/> olur, tahmin edilmez.
/// </summary>
internal sealed class SecurityStatusReport : IReportProvider
{
    /// <summary>VARSAYIM: Defender tanımları günde birkaç kez güncellenir; bir haftadan eski tanım güncellemenin çalışmadığını gösterir.</summary>
    internal static readonly TimeSpan StaleSignatures = TimeSpan.FromDays(7);

    private const string FirewallPolicy = @"SOFTWARE\Policies\Microsoft\WindowsFirewall";
    private const string FirewallLocal = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";
    private const string SystemPolicies = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

    public ReportDescriptor Descriptor { get; } = new(
        new ActionId(SecurityModule.Status),
        ActionCategory.Security,
        new LocalizedText(SecurityText.Title(SecurityModule.Status)),
        new LocalizedText(SecurityText.Description(SecurityModule.Status)),
        ActionScope.Machine);

    public Task<Report> GenerateAsync(ReportEnvironment environment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var registry = environment.Context.Registry;
        var probe = environment.Probes.Security;
        var now = environment.Context.Clock.UtcNow;
        var sections = new List<ReportSection>
        {
            Section("antivirus", Antivirus(probe, now)),
            Section("firewall", Firewall(registry)),
            Section("account", [.. Uac(registry), SmartScreen(registry), Administrators(probe)]),
            Section("device", [SecureBoot(registry), Tpm(probe), MemoryIntegrity(probe), .. Encryption(probe)]),
        };
        ct.ThrowIfCancellationRequested();
        sections.Add(Section("startup", Startup(environment)));
        sections.Add(Section("network", Ports(probe)));
        return Task.FromResult(new Report(Descriptor.Id, now, sections));
    }

    internal static IReadOnlyList<ReportItem> Antivirus(ISecurityProbe probe, DateTimeOffset now)
    {
        var items = new List<ReportItem>();
        var others = (probe.GetAntivirusProducts() ?? []).Where(static p => !p.Name.Contains("Defender", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var product in others)
        {
            items.Add(product switch
            {
                { Enabled: false } => Item("antivirus.product", ReportStatus.Warning, "off", [product.Name], "antivirus.product"),
                { UpToDate: false } => Item("antivirus.product", ReportStatus.Warning, "outdated", [product.Name], "antivirus.product"),
                _ => Item("antivirus.product", ReportStatus.Good, "on", [product.Name]),
            });
        }

        var defender = probe.GetDefender();
        var otherActive = others.Any(static p => p.Enabled);
        if (defender is null)
        {
            items.Add(Item("defender", otherActive ? ReportStatus.Info : ReportStatus.Unknown, "unknown"));
            return items;
        }

        var passive = defender.RunningMode?.Contains("Passive", StringComparison.OrdinalIgnoreCase) == true || defender.AntivirusEnabled == false;
        if (passive)
        {
            // Başka bir antivirüs etkinken Defender'ın pasif olması doğrudur.
            items.Add(otherActive
                ? Item("defender", ReportStatus.Info, "passive")
                : Item("defender", ReportStatus.Bad, "no-protection", remedy: "defender", uri: "windowsdefender://threat"));
            return items;
        }

        items.Add(defender.RealTimeProtectionEnabled switch
        {
            true => Item("defender.realtime", ReportStatus.Good, "on"),
            false => Item("defender.realtime", ReportStatus.Bad, "off", remedy: "defender.realtime", uri: "windowsdefender://threatsettings"),
            null => Item("defender.realtime", ReportStatus.Unknown, "unknown"),
        });

        if (defender.SignatureLastUpdated is { } updated)
        {
            var days = Math.Max(0, (int)(now - updated).TotalDays);
            items.Add(now - updated > StaleSignatures
                ? Item("defender.signatures", ReportStatus.Warning, "stale", [days.ToString(CultureInfo.InvariantCulture)], "defender.signatures", "windowsdefender://threat")
                : Item("defender.signatures", ReportStatus.Good, "fresh", [days.ToString(CultureInfo.InvariantCulture)]));
        }

        items.Add(defender.TamperProtected switch
        {
            true => Item("defender.tamper", ReportStatus.Good, "on"),
            false => Item("defender.tamper", ReportStatus.Warning, "off", remedy: "defender.tamper", uri: "windowsdefender://threatsettings"),
            null => Item("defender.tamper", ReportStatus.Unknown, "unknown"),
        });
        return items;
    }

    /// <summary>Etkin değer: Group Policy değeri varsa o, yoksa yerel profil değeri (Windows'un uygulama sırası).</summary>
    internal static IReadOnlyList<ReportItem> Firewall(IReadOnlyRegistry registry)
    {
        (string Key, string Policy, string Local)[] profiles = [("domain", "DomainProfile", "DomainProfile"), ("private", "PrivateProfile", "StandardProfile"), ("public", "PublicProfile", "PublicProfile")];
        var items = new List<ReportItem>();
        foreach (var (key, policy, local) in profiles)
        {
            var enabled = DWord(registry, FirewallPolicy + "\\" + policy, "EnableFirewall") ?? DWord(registry, FirewallLocal + "\\" + local, "EnableFirewall");
            items.Add(enabled switch
            {
                null => Item("firewall." + key, ReportStatus.Unknown, "unknown"),
                0 => Item("firewall." + key, key == "domain" ? ReportStatus.Warning : ReportStatus.Bad, "off", remedy: "firewall", uri: "windowsdefender://network"),
                _ => Item("firewall." + key, ReportStatus.Good, "on"),
            });
        }

        return items;
    }

    internal static IReadOnlyList<ReportItem> Uac(IReadOnlyRegistry registry)
    {
        if (DWord(registry, SystemPolicies, "EnableLUA") == 0)
        {
            return [Item("uac", ReportStatus.Bad, "off", remedy: "uac")];
        }

        return
        [
            DWord(registry, SystemPolicies, "ConsentPromptBehaviorAdmin") == 0
                ? Item("uac", ReportStatus.Bad, "never-notify", remedy: "uac")
                : DWord(registry, SystemPolicies, "PromptOnSecureDesktop") == 0
                    ? Item("uac", ReportStatus.Warning, "no-secure-desktop", remedy: "uac")
                    : Item("uac", ReportStatus.Good, "on"),
        ];
    }

    /// <summary>
    /// Politika değeri yerel ayarın önüne geçer. Değer yoksa Windows varsayılanı (açık) geçerlidir.
    /// DOĞRULA: 24H2'de "Uygulamaları ve dosyaları denetle" ayarının yazdığı değer (Sandbox).
    /// </summary>
    internal static ReportItem SmartScreen(IReadOnlyRegistry registry)
    {
        var policy = DWord(registry, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen");
        var local = String(registry, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled");
        var off = policy == 0 || (policy is null && string.Equals(local, "Off", StringComparison.OrdinalIgnoreCase));
        return off
            ? Item("smartscreen", ReportStatus.Bad, "off", remedy: "smartscreen", uri: "windowsdefender://appbrowser")
            : Item("smartscreen", ReportStatus.Good, "on");
    }

    internal static ReportItem Administrators(ISecurityProbe probe) =>
        probe.GetLocalAdministrators() is { } members
            ? Item("administrators", ReportStatus.Info, "members", [members.Count.ToString(CultureInfo.InvariantCulture), string.Join(", ", members)], "administrators", "ms-settings:otherusers")
            : Item("administrators", ReportStatus.Unknown, "unknown");

    internal static ReportItem SecureBoot(IReadOnlyRegistry registry) =>
        DWord(registry, @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") switch
        {
            1 => Item("secure-boot", ReportStatus.Good, "on"),
            0 => Item("secure-boot", ReportStatus.Warning, "off", remedy: "secure-boot"),
            _ => Item("secure-boot", ReportStatus.Info, "unsupported"),
        };

    internal static ReportItem Tpm(ISecurityProbe probe) =>
        probe.GetTpm() switch
        {
            null => Item("tpm", ReportStatus.Unknown, "unknown"),
            { Present: false } => Item("tpm", ReportStatus.Warning, "missing", remedy: "tpm"),
            { Enabled: false } or { Activated: false } => Item("tpm", ReportStatus.Warning, "disabled", remedy: "tpm"),
            { SpecVersion: { } spec } when !spec.StartsWith('2') => Item("tpm", ReportStatus.Warning, "old", [spec], "tpm"),
            var tpm => Item("tpm", ReportStatus.Good, "ready", [tpm.SpecVersion ?? "?"]),
        };

    internal static ReportItem MemoryIntegrity(ISecurityProbe probe) =>
        probe.GetDeviceGuard() switch
        {
            null => Item("memory-integrity", ReportStatus.Unknown, "unknown"),
            { HvciRunning: true } => Item("memory-integrity", ReportStatus.Good, "on"),
            _ => Item("memory-integrity", ReportStatus.Warning, "off", remedy: "memory-integrity", uri: "windowsdefender://coreisolation"),
        };

    /// <summary>Home sürümünde BitLocker yoktur (cihaz şifrelemesi olabilir): kapalı sistem birimi uyarıdır, hata değil.</summary>
    internal static IReadOnlyList<ReportItem> Encryption(ISecurityProbe probe)
    {
        if (probe.GetVolumeEncryption() is not { } volumes)
        {
            return [Item("encryption", ReportStatus.Unknown, "unknown")];
        }

        return volumes.Count == 0
            ? [Item("encryption", ReportStatus.Info, "unsupported")]
            : [.. volumes.Select(static v => v.Protection switch
            {
                EncryptionProtection.On => Item("encryption", ReportStatus.Good, "on", [v.Volume]),
                EncryptionProtection.Off => Item("encryption", v.IsOsVolume ? ReportStatus.Warning : ReportStatus.Info, "off", [v.Volume], "encryption"),
                _ => Item("encryption", ReportStatus.Unknown, "volume-unknown", [v.Volume]),
            })];
    }

    /// <summary>Açık başlangıç öğelerinden imzasız, imzası geçersiz ya da dosyası olmayanlar (kullanıcı + makine).</summary>
    internal static IReadOnlyList<ReportItem> Startup(ReportEnvironment environment)
    {
        var context = environment.Context;
        var items = new List<ReportItem>();
        var checkedCount = 0;
        foreach (var scope in new[] { ActionScope.CurrentUser, ActionScope.Machine })
        {
            foreach (var entry in StartupInventory.Read(context.Registry, context.FileSystem, scope, environment.User, environment.System))
            {
                if (entry.IsDisabled || entry.Executable is null)
                {
                    continue;
                }

                checkedCount++;
                var state = context.FileSystem.GetEntry(entry.Executable) is null ? SignatureState.FileNotFound : environment.Probes.Signatures.Verify(entry.Executable);
                if (state != SignatureState.Valid)
                {
                    items.Add(Item("startup.entry", ReportStatus.Warning, state.ToString(), [entry.Name, entry.Executable], "startup.entry"));
                }
            }
        }

        if (items.Count == 0)
        {
            items.Add(Item("startup.entry", ReportStatus.Good, "all-signed", [checkedCount.ToString(CultureInfo.InvariantCulture)]));
        }

        return items;
    }

    /// <summary>
    /// Yalnızca ağdan erişilebilen (loopback dışı) TCP dinleyicileri tek tek listelenir; UDP bağlantısız olduğundan sayı
    /// olarak özetlenir. Port açık olması tek başına sorun değildir: bilgi olarak gösterilir, Uzak Masaüstü uyarıdır.
    /// </summary>
    internal static IReadOnlyList<ReportItem> Ports(ISecurityProbe probe)
    {
        if (probe.GetListeningPorts() is not { } ports)
        {
            return [Item("ports", ReportStatus.Unknown, "unknown")];
        }

        var reachable = ports.Where(static p => !p.IsLoopback).ToList();
        var items = reachable
            .Where(static p => p.Protocol == PortProtocol.Tcp)
            .DistinctBy(static p => (p.Port, p.ProcessId))
            .Select(static p => Item(
                "ports.tcp",
                p.Port == 3389 ? ReportStatus.Warning : ReportStatus.Info,
                p.Port == 3389 ? "rdp" : "listening",
                [p.Port.ToString(CultureInfo.InvariantCulture), p.ProcessName ?? "?", p.ProcessId.ToString(CultureInfo.InvariantCulture)],
                p.Port == 3389 ? "rdp" : null,
                p.Port == 3389 ? "ms-settings:remotedesktop" : null))
            .ToList();
        items.Add(Item("ports.udp", ReportStatus.Info, "count", [reachable.Count(static p => p.Protocol == PortProtocol.Udp).ToString(CultureInfo.InvariantCulture)]));
        return items;
    }

    private static ReportSection Section(string key, IReadOnlyList<ReportItem> items) =>
        new(key, new LocalizedText(SecurityText.Section(key)), items);

    private static ReportItem Item(string key, ReportStatus status, string detail, IReadOnlyList<string>? args = null, string? remedy = null, string? uri = null) =>
        new(
            key,
            new LocalizedText(SecurityText.ItemTitle(key)),
            status,
            new LocalizedText(SecurityText.Detail(key, detail), args ?? []),
            remedy is null ? null : new LocalizedText(SecurityText.Remedy(remedy)),
            uri);

    private static uint? DWord(IReadOnlyRegistry registry, string key, string name) =>
        registry.GetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, key), name)) is { Type: RegistryValueType.DWord } v && v.Span.Length >= 4
            ? BitConverter.ToUInt32(v.Span[..4])
            : null;

    private static string? String(IReadOnlyRegistry registry, string key, string name) =>
        registry.GetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, key), name)) is { Type: RegistryValueType.Sz } v
            ? System.Text.Encoding.Unicode.GetString(v.Span).TrimEnd('\0')
            : null;
}
