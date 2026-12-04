using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Privacy;

/// <summary>Sunum katmanındaki .resx anahtarları. Engine dil bağımsızdır.</summary>
internal static class PrivacyText
{
    public const string TraceValueCount = "privacy.traces.evidence.values";
    public const string PolicyFinding = "privacy.policy.finding";

    public const string PermissionApp = "privacy.permissions.app";
    public const string PermissionInUse = "privacy.permissions.in-use";
    public const string PermissionLastUsed = "privacy.permissions.last-used";
    public const string PermissionRemedy = "privacy.permissions.remedy";
    public const string PermissionAccess = "privacy.permissions.access";
    public const string PermissionAllowed = "privacy.permissions.allowed";
    public const string PermissionDenied = "privacy.permissions.denied";
    public const string PermissionNone = "privacy.permissions.none";

    public const string BrowserSection = "privacy.browser.section";
    public const string BrowserPolicyDetail = "privacy.browser.policy-detail";
    public const string BrowserPolicyRemedy = "privacy.browser.policy-remedy";
    public const string BrowserNoPolicy = "privacy.browser.no-policy";

    public static string Title(string id) => id + ".title";

    public static string Description(string id) => id + ".description";

    public static string TraceFinding(string key) => "privacy.traces.finding." + key;

    public static string TraceWhy(string key) => "privacy.traces.why." + key;

    public static string PolicyTitle(string key) => "privacy.policy." + key + ".title";

    public static string PolicyWhy(string key) => "privacy.policy." + key + ".why";

    public static string PermissionSection(string capability) => "privacy.permissions.section." + capability;

    public static string BrowserPolicy(string kind) => "privacy.browser.policy." + kind;

    /// <summary>Çevrilecek argüman olarak rozet adı.</summary>
    public static string Badge(Policies.PolicyBadge badge) => LocalizedText.ResourceArg("privacy.badge." + badge);
}
