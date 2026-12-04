using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Cleaning;

/// <summary>
/// Sistem temizleyici hedefleri. Prefetch bilinçli olarak yok (temizlenmesi açılışı yavaşlatır).
/// Windows Update indirme önbelleği ve Delivery Optimization servis durdurma gerektirir: Faz 2 (servis yöneticisi ile).
/// </summary>
internal static class SystemTargets
{
    /// <summary>VARSAYIM: 24 saatten yeni geçici dosyalar çalışan kurulumlara/uygulamalara ait olabilir.</summary>
    private static readonly TimeSpan TempMinimumAge = TimeSpan.FromDays(1);

    public static IReadOnlyList<CleaningTarget> UserTemp(ActionEnvironment env) =>
    [
        Safe("user-temp", env.User.Temp) with { MinimumAge = TempMinimumAge },
    ];

    public static IReadOnlyList<CleaningTarget> WindowsTemp(ActionEnvironment env) =>
    [
        Safe("windows-temp", Path.Combine(env.System.Windows, "Temp")) with { MinimumAge = TempMinimumAge },
    ];

    /// <summary>Explorer çalışırken bu dosyalar kilitlidir; kilitli olanlar atlanır ve raporlanır.</summary>
    public static IReadOnlyList<CleaningTarget> ThumbnailCache(ActionEnvironment env) =>
    [
        Safe("thumbnail-cache", Path.Combine(env.User.LocalAppData, "Microsoft", "Windows", "Explorer")) with
        {
            Recursive = false,
            Patterns = ["thumbcache_*.db", "iconcache_*.db"],
        },
    ];

    public static IReadOnlyList<CleaningTarget> ShaderCache(ActionEnvironment env)
    {
        var local = env.User.LocalAppData;
        return
        [
            Safe("shader-cache.directx", Path.Combine(local, "D3DSCache")),
            Safe("shader-cache.nvidia", Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "NVIDIA", "GLCache")),
            Safe("shader-cache.amd", Path.Combine(local, "AMD", "DxCache"), Path.Combine(local, "AMD", "GLCache"), Path.Combine(local, "AMD", "VkCache")),
        ];
    }

    public static IReadOnlyList<CleaningTarget> UserErrorReports(ActionEnvironment env)
    {
        var wer = Path.Combine(env.User.LocalAppData, "Microsoft", "Windows", "WER");
        return [Safe("user-error-reports", Path.Combine(wer, "ReportArchive"), Path.Combine(wer, "ReportQueue"))];
    }

    public static IReadOnlyList<CleaningTarget> SystemErrorReports(ActionEnvironment env)
    {
        var wer = Path.Combine(env.System.ProgramData, "Microsoft", "Windows", "WER");
        return [Safe("error-reports", Path.Combine(wer, "ReportArchive"), Path.Combine(wer, "ReportQueue"))];
    }

    /// <summary>Çökme analizi için değerli olabilir: varsayılan seçili değil, karantinaya alınır. MEMORY.DMP Faz 4'te (Sistem Zayıflatma).</summary>
    public static IReadOnlyList<CleaningTarget> MemoryDumps(ActionEnvironment env) =>
    [
        new CleaningTarget(
            "memory-dumps",
            new LocalizedText(CleaningText.Finding("memory-dumps")),
            new LocalizedText(CleaningText.Why("memory-dumps")),
            [Path.Combine(env.System.Windows, "Minidump")],
            RiskLevel.Low,
            CleanupMode.Quarantine,
            selectedByDefault: false) { Patterns = ["*.dmp"] },
    ];

    private static CleaningTarget Safe(string key, params string[] roots) =>
        new(key, new LocalizedText(CleaningText.Finding(key)), new LocalizedText(CleaningText.Why(key)), roots, RiskLevel.Safe, CleanupMode.Delete);
}
