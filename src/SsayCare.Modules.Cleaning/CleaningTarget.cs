using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Cleaning;

public enum CleanupMode
{
    /// <summary>Doğrudan silme. Yalnızca <see cref="RiskLevel.Safe"/> hedefler (önbellek/temp) için.</summary>
    Delete,

    /// <summary>Karantinaya taşıma; TTL dolana kadar geri alınabilir.</summary>
    Quarantine,
}

/// <summary>
/// Birlikte temizlenen ve tek bir bulgu olarak gösterilen dosya grubu. Yollar Engine tarafında
/// (çağıranın token'ından çözülen klasörlerden) üretilir; istemciden asla gelmez.
/// </summary>
public sealed record CleaningTarget
{
    public CleaningTarget(string key, LocalizedText title, LocalizedText why, IReadOnlyList<string> roots, RiskLevel risk, CleanupMode mode, bool selectedByDefault = true)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(why);
        ArgumentNullException.ThrowIfNull(roots);
        if (!FindingId.IsValid(key))
        {
            throw new ArgumentException($"'{key}' is not a valid finding id.", nameof(key));
        }

        if (roots.Count == 0 || roots.Any(static r => !Path.IsPathFullyQualified(r)))
        {
            throw new ArgumentException($"{key}: roots must be non-empty and fully qualified.", nameof(roots));
        }

        if (mode == CleanupMode.Delete && risk != RiskLevel.Safe)
        {
            // SAFETY.md §4: Safe dışındaki her dosya silmesi karantinadan geçer.
            throw new ArgumentException($"{key}: only Safe targets may be deleted directly.", nameof(mode));
        }

        Key = key;
        Title = title;
        Why = why;
        Roots = roots.Select(static r => Path.TrimEndingDirectorySeparator(r)).ToList();
        Risk = risk;
        Mode = mode;
        SelectedByDefault = selectedByDefault;
    }

    public string Key { get; }

    public LocalizedText Title { get; }

    public LocalizedText Why { get; }

    public IReadOnlyList<string> Roots { get; }

    public RiskLevel Risk { get; }

    public CleanupMode Mode { get; }

    public bool SelectedByDefault { get; }

    public bool Recursive { get; init; } = true;

    /// <summary>Dosya adı desenleri (<c>*</c>, <c>?</c>), büyük/küçük harf duyarsız.</summary>
    public IReadOnlyList<string> Patterns { get; init; } = ["*"];

    /// <summary>Bu süreden yeni dosyalar atlanır (çalışan kurulumların geçici dosyaları gibi).</summary>
    public TimeSpan MinimumAge { get; init; } = TimeSpan.Zero;

    /// <summary>Bunlardan biri çalışıyorsa hedef uygulanmaz (ör. tarayıcı açıkken profil dosyaları). Süreç asla sonlandırılmaz.</summary>
    public IReadOnlyList<string> BlockingProcesses { get; init; } = [];

    public int MaxDepth { get; init; } = 32;
}
