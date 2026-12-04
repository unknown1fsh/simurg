using System.Globalization;
using System.Text;
using SsayCare.Core.Actions;

namespace SsayCare.Rules;

public enum ImportSkipReason
{
    /// <summary>Girdide <c>Warning=</c> var: topluluk riskli işaretlemiş.</summary>
    Warning,

    /// <summary><c>ExcludeKey</c> içeriyor; dışlamayı yok saymak niyetten fazlasını siler.</summary>
    ExcludeKey,

    /// <summary>Yalnızca registry anahtarları; registry kuralı içe alınmaz.</summary>
    RegistryOnly,

    /// <summary>Kök kullanıcının AppData'sı dışında (Program Files, Windows, sürücü kökü...).</summary>
    OutsideProfile,

    /// <summary>Yolda joker var (<c>Profiles\*\cache</c>); güvenle çözülemez.</summary>
    WildcardPath,

    InvalidPath,

    /// <summary>Kural sayısı sınırı doldu.</summary>
    Limit,
}

public sealed record ImportSkip(string Section, ImportSkipReason Reason);

/// <param name="RegistryKeysIgnored">Dosya kısmı alınan girdilerde yok sayılan registry anahtarı sayısı.</param>
public sealed record ImportResult(RulePack Pack, int SectionsImported, IReadOnlyList<ImportSkip> Skipped, int RegistryKeysIgnored);

/// <summary>
/// winapp2.ini (CCleaner/BleachBit topluluk veritabanı) dönüştürücü (ADR-0021 §2). Yalnızca kullanıcının AppData'sındaki
/// dosya anahtarları alınır; her şey Moderate ve karantina olur. Alınmayan her girdi gerekçesiyle raporlanır.
/// </summary>
public static class Winapp2Importer
{
    public static ImportResult Import(string ini)
    {
        ArgumentNullException.ThrowIfNull(ini);
        var rules = new List<CleaningRule>();
        var skipped = new List<ImportSkip>();
        var imported = 0;
        var registryIgnored = 0;
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (section, keys) in Sections(ini))
        {
            var name = section.EndsWith(" *", StringComparison.Ordinal) ? section[..^2] : section;
            var fileKeys = keys.Where(static k => IsNumbered(k.Key, "FileKey")).Select(static k => k.Value).ToList();
            var registryKeys = keys.Count(static k => IsNumbered(k.Key, "RegKey"));
            if (keys.Any(static k => k.Key.Equals("Warning", StringComparison.OrdinalIgnoreCase)))
            {
                skipped.Add(new ImportSkip(name, ImportSkipReason.Warning));
                continue;
            }

            if (keys.Any(static k => IsNumbered(k.Key, "ExcludeKey")))
            {
                skipped.Add(new ImportSkip(name, ImportSkipReason.ExcludeKey));
                continue;
            }

            if (fileKeys.Count == 0)
            {
                skipped.Add(new ImportSkip(name, ImportSkipReason.RegistryOnly));
                continue;
            }

            var parsed = fileKeys.Select(ParseFileKey).ToList();
            if (parsed.FirstOrDefault(static p => p.Reason is not null) is { Reason: { } reason })
            {
                // Bir anahtar bile alınamıyorsa girdinin yarısını uygulamak niyeti değiştirir: bütünüyle atlanır.
                skipped.Add(new ImportSkip(name, reason));
                continue;
            }

            var groups = parsed.GroupBy(static p => (Patterns: string.Join(";", p.Patterns), p.Recursive)).ToList();
            if (rules.Count + groups.Count > RuleLimits.Imported.MaxRules)
            {
                skipped.Add(new ImportSkip(name, ImportSkipReason.Limit));
                continue;
            }

            var baseId = UniqueId(name, usedIds);
            var index = 0;
            foreach (var group in groups)
            {
                rules.Add(new CleaningRule(
                    groups.Count == 1 ? baseId : $"{baseId}.{++index}",
                    name.Length > 128 ? name[..128] : name,
                    RiskLevel.Moderate,
                    RuleMode.Quarantine,
                    [.. group.Select(static p => p.Root!).Distinct()],
                    group.First().Patterns,
                    group.Key.Recursive,
                    MinimumAgeDays: 0,
                    BlockingProcesses: []));
            }

            imported++;
            registryIgnored += registryKeys;
        }

        return new ImportResult(new RulePack(RulePack.CurrentVersion, rules), imported, skipped, registryIgnored);
    }

    private static IEnumerable<(string Section, List<KeyValuePair<string, string>> Keys)> Sections(string ini)
    {
        string? section = null;
        var keys = new List<KeyValuePair<string, string>>();
        foreach (var raw in ini.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                if (section is not null)
                {
                    yield return (section, keys);
                }

                section = line[1..^1].Trim();
                keys = [];
                continue;
            }

            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (section is not null && equals > 0)
            {
                keys.Add(new(line[..equals].Trim(), line[(equals + 1)..].Trim()));
            }
        }

        if (section is not null)
        {
            yield return (section, keys);
        }
    }

    private static (RuleRoot? Root, IReadOnlyList<string> Patterns, bool Recursive, ImportSkipReason? Reason) ParseFileKey(string value)
    {
        var parts = value.Split('|');
        var path = parts[0].Trim().TrimEnd('\\');
        var patterns = parts.Length > 1
            ? parts[1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(static p => p == "*.*" ? "*" : p).ToList()
            : ["*"];
        var flags = parts.Length > 2 ? parts[2].ToUpperInvariant() : string.Empty;
        var recursive = flags.Contains("RECURSE", StringComparison.Ordinal) || flags.Contains("REMOVESELF", StringComparison.Ordinal);

        if (path.IndexOfAny(['*', '?']) >= 0)
        {
            return (null, patterns, recursive, ImportSkipReason.WildcardPath);
        }

        if (Map(path) is not { } root)
        {
            return (null, patterns, recursive, ImportSkipReason.OutsideProfile);
        }

        if (!RulePackReader.IsValidRelativePath(root.Path) || patterns.Count is 0 or > 16 || patterns.Any(static p => p.IndexOfAny(['\\', '/', ':']) >= 0 || p.Length > 64))
        {
            return (null, patterns, recursive, ImportSkipReason.InvalidPath);
        }

        return (root, patterns, recursive, null);
    }

    private static RuleRoot? Map(string path)
    {
        (string Prefix, RuleBase Base)[] prefixes =
        [
            (@"%LocalAppData%\", RuleBase.LocalAppData),
            (@"%AppData%\", RuleBase.RoamingAppData),
            (@"%UserProfile%\AppData\Local\", RuleBase.LocalAppData),
            (@"%UserProfile%\AppData\Roaming\", RuleBase.RoamingAppData),
        ];
        foreach (var (prefix, ruleBase) in prefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && path.Length > prefix.Length)
            {
                return new RuleRoot(ruleBase, path[prefix.Length..]);
            }
        }

        return null;
    }

    private static string UniqueId(string name, HashSet<string> used)
    {
        var builder = new StringBuilder("w2.");
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
            else if (builder[^1] != '-' && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append('-');
            }
        }

        var id = builder.ToString().TrimEnd('-');
        id = id.Length > 80 ? id[..80].TrimEnd('-') : id;
        if (id == "w2.")
        {
            id = "w2.entry";
        }

        var candidate = id;
        for (var n = 2; !used.Add(candidate); n++)
        {
            candidate = $"{id}-{n}";
        }

        return candidate;
    }

    private static bool IsNumbered(string key, string prefix) =>
        key.Length > prefix.Length && key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && key.AsSpan(prefix.Length).IndexOfAnyExceptInRange('0', '9') < 0;
}
