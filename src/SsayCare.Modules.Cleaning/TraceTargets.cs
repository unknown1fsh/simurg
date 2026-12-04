using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Cleaning;

/// <summary>Kullanım izi dosyaları (ADR-0019). Yalnızca çağıranın profilinde; alt klasörlere inilmez.</summary>
internal static class TraceTargets
{
    private static string Recent(ActionEnvironment env) => Path.Combine(env.User.RoamingAppData, "Microsoft", "Windows", "Recent");

    /// <summary>Son kullanılan öğe kısayolları; Windows bunları kullanım sırasında yeniden üretir.</summary>
    public static IReadOnlyList<CleaningTarget> RecentItems(ActionEnvironment env) =>
    [
        new CleaningTarget(
            "recent-items",
            new LocalizedText(CleaningText.Finding("recent-items")),
            new LocalizedText(CleaningText.Why("recent-items")),
            [Recent(env)],
            RiskLevel.Safe,
            CleanupMode.Delete) { Recursive = false, Patterns = ["*.lnk"] },
    ];

    /// <summary>
    /// Atlama listeleri sabitlenmiş öğeleri de taşır: karantinaya alınır ve varsayılan seçili değildir. Geri alınana kadar
    /// içerik karantinada (ACL'li) kalır; gizlilik kazancı TTL sonunda tamamlanır.
    /// </summary>
    public static IReadOnlyList<CleaningTarget> JumpLists(ActionEnvironment env) =>
    [
        new CleaningTarget(
            "jump-lists",
            new LocalizedText(CleaningText.Finding("jump-lists")),
            new LocalizedText(CleaningText.Why("jump-lists")),
            [Path.Combine(Recent(env), "AutomaticDestinations"), Path.Combine(Recent(env), "CustomDestinations")],
            RiskLevel.Low,
            CleanupMode.Quarantine,
            selectedByDefault: false) { Recursive = false, Patterns = ["*.automaticDestinations-ms", "*.customDestinations-ms"] },
    ];
}
