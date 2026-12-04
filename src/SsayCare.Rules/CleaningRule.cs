using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;

namespace SsayCare.Rules;

/// <summary>Kural kökünün dayandığı, çağıranın token'ından çözülen klasör (ADR-0013). Mutlak yol yoktur.</summary>
public enum RuleBase
{
    LocalAppData,
    RoamingAppData,
}

public enum RuleMode
{
    /// <summary>Doğrudan silme; yalnızca Safe kurallar.</summary>
    Delete,

    /// <summary>Karantinaya taşıma.</summary>
    Quarantine,
}

/// <param name="Path">Tabana göreli yol: köklü olamaz, <c>..</c> ya da joker içeremez.</param>
public sealed record RuleRoot(RuleBase Base, string Path)
{
    /// <summary>Çağıranın klasörüne çözülmüş mutlak yol; taban dışına çıkıyorsa <c>null</c>.</summary>
    public string? Resolve(UserFolders user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var baseDirectory = System.IO.Path.TrimEndingDirectorySeparator(Base == RuleBase.LocalAppData ? user.LocalAppData : user.RoamingAppData);
        var full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDirectory, Path)));
        return full.StartsWith(baseDirectory + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : null;
    }
}

/// <summary>
/// Bir temizlik kuralı (ADR-0021 §1). Yerleşik kuralların metni <c>{TextPrefix}.{Id}.finding|why</c> anahtarlarındadır;
/// içe aktarılan kuralların adı <see cref="Name"/> ile gelir ve çeviri anahtarına argüman olarak geçer.
/// </summary>
public sealed record CleaningRule(
    string Id,
    string? Name,
    RiskLevel Risk,
    RuleMode Mode,
    IReadOnlyList<RuleRoot> Roots,
    IReadOnlyList<string> Patterns,
    bool Recursive,
    int MinimumAgeDays,
    IReadOnlyList<string> BlockingProcesses);

public sealed record RulePack(int Version, IReadOnlyList<CleaningRule> Rules)
{
    public const int CurrentVersion = 1;

    public static RulePack Empty { get; } = new(CurrentVersion, []);
}

/// <summary>Okuyucunun sınırları: yerleşik paket ve kullanıcı dosyası aynı okuyucudan, farklı sınırlarla geçer.</summary>
public sealed record RuleLimits(int MaxBytes, int MaxRules, RiskLevel MaxRisk)
{
    public static RuleLimits BuiltIn { get; } = new(1024 * 1024, 500, RiskLevel.Low);

    /// <summary>İçe aktarılan kurallar: ADR-0021 §2.</summary>
    public static RuleLimits Imported { get; } = new(4 * 1024 * 1024, 2000, RiskLevel.Moderate);
}

public sealed class RuleFormatException(string message) : FormatException(message);

internal static class RuleText
{
    public static bool IsValidId(string id) => id.Length is > 0 and <= 96 && FindingId.IsValid(id);
}
