using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Privacy;

/// <summary>Sunum katmanındaki .resx anahtarları. Engine dil bağımsızdır.</summary>
internal static class PrivacyText
{
    public const string TraceValueCount = "privacy.traces.evidence.values";
    public const string PolicyFinding = "privacy.policy.finding";

    public static string Title(string id) => id + ".title";

    public static string Description(string id) => id + ".description";

    public static string TraceFinding(string key) => "privacy.traces.finding." + key;

    public static string TraceWhy(string key) => "privacy.traces.why." + key;

    public static string PolicyTitle(string key) => "privacy.policy." + key + ".title";

    public static string PolicyWhy(string key) => "privacy.policy." + key + ".why";

    /// <summary>Çevrilecek argüman olarak rozet adı.</summary>
    public static string Badge(Policies.PolicyBadge badge) => LocalizedText.ResourceArg("privacy.badge." + badge);
}
