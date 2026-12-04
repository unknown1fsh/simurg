using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Rules;

namespace SsayCare.Modules.Cleaning;

/// <summary>
/// Kural paketlerini temizlik hedeflerine çevirir (ADR-0021 §1–2). Kökler çağıranın AppData klasörlerine çözülür; dışarı
/// çıkan kök düşer. Engine bunun üstüne kapsam denetimini (<c>IsWithinCallerScope</c>) yine uygular.
/// </summary>
internal static class RuleTargets
{
    /// <summary>İstemcinin içe aktarılan kuralları yazdığı yer: çağıranın LocalAppData'sı (ADR-0021 §2).</summary>
    public static string ImportedFile(UserFolders user) => Path.Combine(user.LocalAppData, "SsayCare", "rules", "imported.json");

    public static IReadOnlyList<CleaningTarget> AppCaches(ActionEnvironment env) =>
        Convert(BuiltInRules.Apps, env, static rule => (
            new LocalizedText(CleaningText.Finding("apps." + rule.Id)),
            new LocalizedText(CleaningText.Why("apps." + rule.Id)),
            "apps." + rule.Id));

    /// <summary>
    /// Kullanıcı dosyası taklitli analizde, çağıranın kimliğiyle okunur ve yeniden doğrulanır. Okunamayan ya da geçersiz
    /// dosya hiç hedef üretmez: yarım uygulanmış kural paketi olmaz.
    /// </summary>
    public static IReadOnlyList<CleaningTarget> Imported(ActionEnvironment env, IReadOnlyFileSystem fileSystem)
    {
        var text = fileSystem.ReadSmallTextFile(ImportedFile(env.User), RuleLimits.Imported.MaxBytes);
        if (text is null)
        {
            return [];
        }

        RulePack pack;
        try
        {
            pack = RulePackReader.Read(text, RuleLimits.Imported);
        }
        catch (RuleFormatException)
        {
            return [];
        }

        return Convert(pack, env, static rule => (
            new LocalizedText("cleaning.finding.imported", rule.Name ?? rule.Id),
            new LocalizedText("cleaning.why.imported"),
            "imported." + rule.Id));
    }

    private static List<CleaningTarget> Convert(RulePack pack, ActionEnvironment env, Func<CleaningRule, (LocalizedText Title, LocalizedText Why, string Key)> text)
    {
        var targets = new List<CleaningTarget>();
        foreach (var rule in pack.Rules)
        {
            var roots = rule.Roots.Select(r => r.Resolve(env.User)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (roots.Count == 0)
            {
                continue;
            }

            var (title, why, key) = text(rule);
            targets.Add(new CleaningTarget(
                key,
                title,
                why,
                roots,
                rule.Risk,
                rule.Mode == RuleMode.Delete ? CleanupMode.Delete : CleanupMode.Quarantine,
                selectedByDefault: rule.Risk <= RiskLevel.Low)
            {
                Recursive = rule.Recursive,
                Patterns = rule.Patterns,
                MinimumAge = TimeSpan.FromDays(rule.MinimumAgeDays),
                BlockingProcesses = rule.BlockingProcesses,
            });
        }

        return targets;
    }
}
