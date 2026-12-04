using SsayCare.Core.Actions;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Registry;

namespace SsayCare.Modules.Privacy.Policies;

/// <summary>Kullanıcıya gösterilen öneri düzeyi (CLAUDE.md §6.5).</summary>
public enum PolicyBadge
{
    Recommended,
    Partial,
    NotRecommended,
}

/// <param name="Key">Kararlı kimlik; bulgu kimliği ve metin anahtarı buradan türer.</param>
/// <param name="Values">Uygulanacak politika değerleri. Hepsi zaten hedefteyse politika "uygulanmış" sayılır.</param>
internal sealed record PolicyDefinition(
    string Key,
    ActionScope Scope,
    PolicyBadge Badge,
    OsRequirement Compatibility,
    IReadOnlyList<(RegistryValuePath Path, RegistryValue Value)> Values);

/// <summary>
/// Gizlilik politikaları (ADR-0019). Yalnızca belgelenmiş ADMX politikaları: her girdinin Group Policy karşılığı yorumda
/// yazılıdır. Ayarlar uygulamasının iç değerleri kullanılmaz; Faz 2 ayar kataloğundakiler (web araması, öneriler, Copilot,
/// Recall, tüketici deneyimleri) tekrar edilmez. Güvenlik ürünlerine ve Windows Update'e dokunan girdi yoktur.
/// DOĞRULA (Sandbox): her girdinin <c>gpresult /h</c> çıktısında görünmesi.
/// </summary>
internal static class PolicyCatalog
{
    private const string Windows = @"SOFTWARE\Policies\Microsoft\Windows";
    private const string DataCollection = Windows + @"\DataCollection";

    public static IReadOnlyList<PolicyDefinition> All { get; } =
    [
        // Windows Components > Data Collection > Allow Diagnostic Data = "Send required diagnostic data" (1).
        // 0 (kapalı) yalnızca Enterprise/Education/Server'da geçerlidir; diğer sürümler 0'ı 1 olarak uygular. Etkisiz
        // bir değer yazmamak için her sürümde 1 kullanılır.
        Machine("telemetry", PolicyBadge.Recommended, (DataCollection, "AllowTelemetry", 1)),

        // Data Collection > Do not show feedback notifications.
        Machine("feedback", PolicyBadge.Recommended, (DataCollection, "DoNotShowFeedbackNotifications", 1)),

        // System > OS Policies > Enables Activity Feed / Allow publishing / Allow upload of User Activities.
        Machine(
            "activity-history",
            PolicyBadge.Recommended,
            (Windows + @"\System", "EnableActivityFeed", 0),
            (Windows + @"\System", "PublishUserActivities", 0),
            (Windows + @"\System", "UploadUserActivities", 0)),

        // System > User Profiles > Turn off the advertising ID.
        Machine("advertising-id", PolicyBadge.Recommended, (Windows + @"\AdvertisingInfo", "DisabledByGroupPolicy", 1)),

        // System > Internet Communication Management > Turn off handwriting personalization data sharing /
        // Turn off handwriting recognition error reporting.
        Machine(
            "handwriting",
            PolicyBadge.Recommended,
            (Windows + @"\TabletPC", "PreventHandwritingDataSharing", 1),
            (Windows + @"\HandwritingErrorReports", "PreventHandwritingErrorReports", 1)),

        // Data Collection > Limit Diagnostic Log Collection / Limit Dump Collection. Microsoft desteğinin sorun gidermesini
        // kısıtlar: kısmen önerilir.
        Machine(
            "diagnostic-logs",
            PolicyBadge.Partial,
            (DataCollection, "LimitDiagnosticLogCollection", 1),
            (DataCollection, "LimitDumpCollection", 1)),

        // Control Panel > Regional and Language Options > Allow users to enable online speech recognition services.
        // Çevrimiçi konuşma tanımayı ve yazma kişiselleştirmesini kapatır.
        Machine("online-speech", PolicyBadge.Partial, (@"SOFTWARE\Policies\Microsoft\InputPersonalization", "AllowInputPersonalization", 0)),

        // Windows Components > Windows Error Reporting > Disable Windows Error Reporting. Çökme raporları ve çözümleri de kapanır.
        Machine("error-reporting", PolicyBadge.Partial, (Windows + @"\Windows Error Reporting", "Disabled", 1)),

        // System > OS Policies > Allow Clipboard synchronization across devices = Disabled.
        Machine("cloud-clipboard", PolicyBadge.Partial, (Windows + @"\System", "AllowCrossDeviceClipboard", 0)),

        // Windows Components > Location and Sensors > Turn off location. "Cihazımı bul", otomatik saat dilimi ve konum
        // kullanan uygulamaları bozar: önerilmez; ayrı ve Moderate riskli eylemdedir.
        Machine("location", PolicyBadge.NotRecommended, (Windows + @"\LocationAndSensors", "DisableLocation", 1)),

        // User Configuration > Windows Components > Cloud Content > Do not use diagnostic data for tailored experiences.
        User("tailored-experiences", PolicyBadge.Recommended, (@"Software\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData", 1)),
    ];

    private static PolicyDefinition Machine(string key, PolicyBadge badge, params (string Key, string Name, uint Value)[] values) =>
        Define(key, ActionScope.Machine, RegistryRoot.LocalMachine, badge, values);

    private static PolicyDefinition User(string key, PolicyBadge badge, params (string Key, string Name, uint Value)[] values) =>
        Define(key, ActionScope.CurrentUser, RegistryRoot.CurrentUser, badge, values);

    private static PolicyDefinition Define(string key, ActionScope scope, RegistryRoot root, PolicyBadge badge, (string Key, string Name, uint Value)[] values) =>
        new(
            key,
            scope,
            badge,
            OsRequirement.Windows10V22H2OrLater,
            [.. values.Select(v => (new RegistryValuePath(new RegistryKeyPath(root, v.Key), v.Name), RegistryValue.FromDWord(v.Value)))]);
}
