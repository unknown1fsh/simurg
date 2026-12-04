using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Cleaning.Browsers;

/// <summary>
/// Tarayıcı temizlik hedefleri. Tarayıcı açıksa hedef uygulanmaz (süreç asla sonlandırılmaz).
/// Firefox geçmişi sunulmaz: geçmiş, yer imleriyle aynı veritabanındadır (places.sqlite); dosya düzeyinde
/// silmek yer imlerini de siler. Satır düzeyi temizlik ve çerez beyaz listesi sonraki adımdır.
/// </summary>
internal static class BrowserTargets
{
    private static readonly string[] ChromiumCacheFolders = ["Cache", "Code Cache", "GPUCache"];

    private static readonly string[] ChromiumHistoryFiles =
    [
        "History", "History-journal", "Visited Links", "Top Sites", "Top Sites-journal", "Shortcuts", "Shortcuts-journal",
    ];

    public static IReadOnlyList<CleaningTarget> Cache(ActionEnvironment env, IReadOnlyFileSystem fs) =>
        BrowserLocator.Find(env.User, fs)
            .Select(p => Target(p, "cache", RiskLevel.Safe, CleanupMode.Delete, true, p.Engine == BrowserEngine.Chromium
                ? ChromiumCacheFolders.Select(f => Path.Combine(p.CacheDirectory, f)).ToList()
                : [Path.Combine(p.CacheDirectory, "cache2")]))
            .ToList();

    public static IReadOnlyList<CleaningTarget> History(ActionEnvironment env, IReadOnlyFileSystem fs) =>
        BrowserLocator.Find(env.User, fs)
            .Where(static p => p.Engine == BrowserEngine.Chromium)
            .Select(p => Target(p, "history", RiskLevel.Low, CleanupMode.Quarantine, false, [p.ProfileDirectory]) with
            {
                Recursive = false,
                Patterns = ChromiumHistoryFiles,
            })
            .ToList();

    public static IReadOnlyList<CleaningTarget> Cookies(ActionEnvironment env, IReadOnlyFileSystem fs) =>
        BrowserLocator.Find(env.User, fs)
            .Select(p => p.Engine == BrowserEngine.Chromium
                ? Target(p, "cookies", RiskLevel.Low, CleanupMode.Quarantine, false, [p.ProfileDirectory, Path.Combine(p.ProfileDirectory, "Network")]) with
                {
                    Recursive = false,
                    Patterns = ["Cookies", "Cookies-journal"],
                }
                : Target(p, "cookies", RiskLevel.Low, CleanupMode.Quarantine, false, [p.ProfileDirectory]) with
                {
                    Recursive = false,
                    Patterns = ["cookies.sqlite", "cookies.sqlite-wal", "cookies.sqlite-shm"],
                })
            .ToList();

    private static CleaningTarget Target(BrowserProfile profile, string kind, RiskLevel risk, CleanupMode mode, bool selected, IReadOnlyList<string> roots) =>
        new(
            $"{profile.Id}.{profile.ProfileKey}.{kind}",
            new LocalizedText(CleaningText.Finding("browser-" + kind), [profile.Name, profile.ProfileName]),
            new LocalizedText(CleaningText.Why("browser-" + kind)),
            roots,
            risk,
            mode,
            selected)
        {
            BlockingProcesses = [profile.ProcessName],
        };
}
