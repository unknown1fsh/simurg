using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Reports;

namespace SsayCare.Modules.Privacy.Reports;

/// <summary>
/// Kamera, mikrofon ve konuma hangi uygulamanın en son ne zaman eriştiği (ADR-0019 §6). Kaynak Windows'un
/// <c>CapabilityAccessManager\ConsentStore</c> kayıtlarıdır (Ayarlar > Gizlilik sayfasının da kullandığı veri).
/// VARSAYIM: Windows 10 1903+ biçimi: uygulama başına <c>LastUsedTimeStart</c>/<c>LastUsedTimeStop</c> (QWORD FILETIME);
/// paketsiz uygulamalar <c>NonPackaged</c> altında, yoldaki <c>\</c> yerine <c>#</c> ile. DOĞRULA: 24H2/25H2.
/// </summary>
internal sealed class PermissionAuditReport : IReportProvider
{
    private const string ConsentStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";
    private const int MaxAppsPerCapability = 30;

    private static readonly (string Capability, string Settings)[] Capabilities =
    [
        ("webcam", "ms-settings:privacy-webcam"),
        ("microphone", "ms-settings:privacy-microphone"),
        ("location", "ms-settings:privacy-location"),
    ];

    public ReportDescriptor Descriptor { get; } = new(
        new ActionId(PrivacyModule.PermissionsReport),
        ActionCategory.Privacy,
        new LocalizedText(PrivacyText.Title(PrivacyModule.PermissionsReport)),
        new LocalizedText(PrivacyText.Description(PrivacyModule.PermissionsReport)),
        ActionScope.CurrentUser);

    public Task<Report> GenerateAsync(ReportEnvironment environment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var registry = environment.Context.Registry;
        var sections = new List<ReportSection>();
        foreach (var (capability, settings) in Capabilities)
        {
            ct.ThrowIfCancellationRequested();
            var root = new RegistryKeyPath(RegistryRoot.CurrentUser, ConsentStore + "\\" + capability);
            var uses = Apps(registry, root)
                .Concat(registry.GetSubKeyNames(root.Child("NonPackaged")).Select(name => (Name: name.Replace('#', '\\'), Key: root.Child("NonPackaged").Child(name))))
                .Select(app => Use(registry, app.Name, app.Key))
                .OfType<AppUse>()
                .OrderByDescending(static u => u.InUse)
                .ThenByDescending(static u => u.LastUsed)
                .Take(MaxAppsPerCapability)
                .Select(u => u.InUse
                    ? new ReportItem("app", new LocalizedText(PrivacyText.PermissionApp, [u.Name]), ReportStatus.Warning, new LocalizedText(PrivacyText.PermissionInUse), new LocalizedText(PrivacyText.PermissionRemedy), settings)
                    : new ReportItem("app", new LocalizedText(PrivacyText.PermissionApp, [u.Name]), ReportStatus.Info, new LocalizedText(PrivacyText.PermissionLastUsed, [LocalizedText.TimeArg(u.LastUsed)])))
                .ToList();

            var access = String(registry, new RegistryValuePath(root, "Value"));
            var items = new List<ReportItem>
            {
                new(
                    "access",
                    new LocalizedText(PrivacyText.PermissionAccess),
                    ReportStatus.Info,
                    new LocalizedText(string.Equals(access, "Deny", StringComparison.OrdinalIgnoreCase) ? PrivacyText.PermissionDenied : PrivacyText.PermissionAllowed),
                    null,
                    settings),
            };
            items.AddRange(uses.Count == 0 ? [new ReportItem("app", new LocalizedText(PrivacyText.PermissionNone), ReportStatus.Good)] : uses);
            sections.Add(new ReportSection(capability, new LocalizedText(PrivacyText.PermissionSection(capability)), items));
        }

        return Task.FromResult(new Report(Descriptor.Id, environment.Context.Clock.UtcNow, sections));
    }

    private static IEnumerable<(string Name, RegistryKeyPath Key)> Apps(IReadOnlyRegistry registry, RegistryKeyPath root) =>
        registry.GetSubKeyNames(root)
            .Where(static n => !n.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
            .Select(n => (PackageName(n), root.Child(n)));

    /// <summary>"Microsoft.WindowsCamera_8wekyb3d8bbwe" → "Microsoft.WindowsCamera" (yayımcı kimliği ayrıntıdır).</summary>
    private static string PackageName(string familyName) =>
        familyName.LastIndexOf('_') is var i and > 0 ? familyName[..i] : familyName;

    private static AppUse? Use(IReadOnlyRegistry registry, string name, RegistryKeyPath key)
    {
        var start = QWord(registry, new RegistryValuePath(key, "LastUsedTimeStart"));
        var stop = QWord(registry, new RegistryValuePath(key, "LastUsedTimeStop"));
        if (start is not > 0)
        {
            return null;
        }

        var inUse = stop is 0 or null;
        var last = (long)Math.Max(start.Value, stop ?? 0);
        return last > DateTimeOffset.MaxValue.ToFileTime() ? null : new AppUse(name, DateTimeOffset.FromFileTime(last), inUse);
    }

    private static ulong? QWord(IReadOnlyRegistry registry, RegistryValuePath path) =>
        registry.GetValue(path) is { Type: RegistryValueType.QWord } v && v.Span.Length >= 8 ? BitConverter.ToUInt64(v.Span[..8]) : null;

    private static string? String(IReadOnlyRegistry registry, RegistryValuePath path) =>
        registry.GetValue(path) is { Type: RegistryValueType.Sz } v ? System.Text.Encoding.Unicode.GetString(v.Span).TrimEnd('\0') : null;

    private sealed record AppUse(string Name, DateTimeOffset LastUsed, bool InUse);
}
