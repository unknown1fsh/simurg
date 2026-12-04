using SsayCare.Core.Actions;
using SsayCare.Modules.Cleaning.Browsers;

namespace SsayCare.Modules.Cleaning;

/// <summary>Temizlik modülünün Engine kataloğuna kaydettiği eylemler.</summary>
public static class CleaningModule
{
    public const string UserTemp = "cleaning.system.user-temp";
    public const string WindowsTemp = "cleaning.system.windows-temp";
    public const string ThumbnailCache = "cleaning.system.thumbnail-cache";
    public const string ShaderCache = "cleaning.system.shader-cache";
    public const string UserErrorReports = "cleaning.system.user-error-reports";
    public const string SystemErrorReports = "cleaning.system.error-reports";
    public const string MemoryDumps = "cleaning.system.memory-dumps";
    public const string BrowserCache = "cleaning.browser.cache";
    public const string BrowserHistory = "cleaning.browser.history";
    public const string BrowserCookies = "cleaning.browser.cookies";

    /// <summary>Dosya izleri Gizlilik sayfasında görünür; dosya altyapısı bu modüldedir (ADR-0019).</summary>
    public const string RecentItems = "privacy.traces.recent-items";
    public const string JumpLists = "privacy.traces.jump-lists";

    /// <summary>Geliştirici temizliği (ADR-0020 §2): önbellekler ve yeniden üretilebilir proje çıktıları.</summary>
    public const string DeveloperCaches = "cleaning.developer.caches";
    public const string DeveloperArtifacts = "cleaning.developer.artifacts";

    /// <summary>Kural paketlerinden gelen eylemler (ADR-0021 §1–2): yerleşik uygulama önbellekleri ve içe aktarılan kurallar.</summary>
    public const string AppCaches = "cleaning.apps";
    public const string ImportedRules = "cleaning.imported";

    /// <summary>Hızlı Temizlik (yüzen buton, zamanlayıcı) yalnızca bu Safe ve kullanıcı kapsamlı eylemleri çalıştırır.</summary>
    public static IReadOnlyList<string> QuickClean { get; } = [UserTemp, ThumbnailCache, ShaderCache, UserErrorReports, BrowserCache];

    public static IReadOnlyList<IActionProvider> Providers { get; } =
    [
        new FileCleaningProvider(UserTemp, ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, (e, _) => SystemTargets.UserTemp(e)),
        new FileCleaningProvider(WindowsTemp, ActionScope.Machine, RiskLevel.Safe, CleanupMode.Delete, (e, _) => SystemTargets.WindowsTemp(e)),
        new FileCleaningProvider(ThumbnailCache, ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, (e, _) => SystemTargets.ThumbnailCache(e)),
        new FileCleaningProvider(ShaderCache, ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, (e, _) => SystemTargets.ShaderCache(e)),
        new FileCleaningProvider(UserErrorReports, ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, (e, _) => SystemTargets.UserErrorReports(e)),
        new FileCleaningProvider(SystemErrorReports, ActionScope.Machine, RiskLevel.Safe, CleanupMode.Delete, (e, _) => SystemTargets.SystemErrorReports(e)),
        new FileCleaningProvider(MemoryDumps, ActionScope.Machine, RiskLevel.Low, CleanupMode.Quarantine, (e, _) => SystemTargets.MemoryDumps(e)),
        new FileCleaningProvider(BrowserCache, ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, BrowserTargets.Cache),
        new FileCleaningProvider(BrowserHistory, ActionScope.CurrentUser, RiskLevel.Low, CleanupMode.Quarantine, BrowserTargets.History),
        new FileCleaningProvider(BrowserCookies, ActionScope.CurrentUser, RiskLevel.Low, CleanupMode.Quarantine, BrowserTargets.Cookies),
        new FileCleaningProvider(RecentItems, ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, (e, _) => TraceTargets.RecentItems(e), ActionCategory.Privacy),
        new FileCleaningProvider(JumpLists, ActionScope.CurrentUser, RiskLevel.Low, CleanupMode.Quarantine, (e, _) => TraceTargets.JumpLists(e), ActionCategory.Privacy),
        new FileCleaningProvider(DeveloperCaches, ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, (e, _) => DeveloperTargets.Caches(e)),
        new FileCleaningProvider(DeveloperArtifacts, ActionScope.CurrentUser, RiskLevel.Low, CleanupMode.Quarantine, DeveloperTargets.Artifacts),
        new FileCleaningProvider(AppCaches, ActionScope.CurrentUser, RiskLevel.Safe, CleanupMode.Delete, (e, _) => RuleTargets.AppCaches(e)),
        new FileCleaningProvider(ImportedRules, ActionScope.CurrentUser, RiskLevel.Moderate, CleanupMode.Quarantine, RuleTargets.Imported),
    ];
}
