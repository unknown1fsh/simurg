using System.Text;
using System.Text.Json;
using SsayCare.Core.Actions;

namespace SsayCare.Rules;

/// <summary>
/// Kural paketinin katı okuyucusu (ADR-0021 §1). Bilinmeyen alan, eksik zorunlu alan, köklü/<c>..</c> içeren yol, yol
/// ayırıcılı desen, sınırı aşan risk ya da Safe olmayan doğrudan silme paketi bütünüyle reddeder: yarım paket uygulanmaz.
/// </summary>
public static class RulePackReader
{
    private static readonly HashSet<string> RuleFields = new(StringComparer.Ordinal)
    {
        "id", "name", "risk", "mode", "roots", "patterns", "recursive", "minimumAgeDays", "blockingProcesses",
    };

    private static readonly char[] Wildcards = ['*', '?'];

    public static RulePack Read(ReadOnlySpan<byte> json, RuleLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (json.Length > limits.MaxBytes)
        {
            throw new RuleFormatException($"Rule file is larger than {limits.MaxBytes} bytes.");
        }

        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, MaxDepth = 8 });
            using var document = JsonDocument.ParseValue(ref reader);
            return ReadPack(document.RootElement, limits);
        }
        catch (JsonException ex)
        {
            throw new RuleFormatException("Rule file is not valid JSON: " + ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new RuleFormatException("Rule file has a value of the wrong type: " + ex.Message);
        }
    }

    public static RulePack Read(string json, RuleLimits limits) => Read(Encoding.UTF8.GetBytes(json ?? string.Empty), limits);

    private static RulePack ReadPack(JsonElement root, RuleLimits limits)
    {
        Expect(root.ValueKind == JsonValueKind.Object, "The root must be an object.");
        foreach (var property in root.EnumerateObject())
        {
            Expect(property.Name is "version" or "rules", $"Unknown field '{property.Name}'.");
        }

        Expect(root.TryGetProperty("version", out var version) && version.GetInt32() == RulePack.CurrentVersion, $"Version must be {RulePack.CurrentVersion}.");
        Expect(root.TryGetProperty("rules", out var rules) && rules.ValueKind == JsonValueKind.Array, "'rules' must be an array.");
        Expect(rules.GetArrayLength() <= limits.MaxRules, $"At most {limits.MaxRules} rules are allowed.");

        var list = new List<CleaningRule>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in rules.EnumerateArray())
        {
            var rule = ReadRule(element, limits);
            Expect(ids.Add(rule.Id), $"Duplicate rule id '{rule.Id}'.");
            list.Add(rule);
        }

        return new RulePack(RulePack.CurrentVersion, list);
    }

    private static CleaningRule ReadRule(JsonElement element, RuleLimits limits)
    {
        Expect(element.ValueKind == JsonValueKind.Object, "Each rule must be an object.");
        foreach (var property in element.EnumerateObject())
        {
            Expect(RuleFields.Contains(property.Name), $"Unknown rule field '{property.Name}'.");
        }

        var id = String(element, "id") ?? throw new RuleFormatException("A rule has no id.");
        Expect(RuleText.IsValidId(id), $"Invalid rule id '{id}'.");
        var name = String(element, "name");
        Expect(name is null || (name.Length <= 128 && !name.Any(char.IsControl)), $"{id}: invalid name.");

        var risk = Enum<RiskLevel>(element, "risk", id);
        Expect(risk <= limits.MaxRisk, $"{id}: risk {risk} is above the allowed {limits.MaxRisk}.");
        var mode = Enum<RuleMode>(element, "mode", id);
        Expect(mode == RuleMode.Quarantine || risk == RiskLevel.Safe, $"{id}: only Safe rules may delete directly.");

        Expect(element.TryGetProperty("roots", out var rootsElement) && rootsElement.ValueKind == JsonValueKind.Array, $"{id}: 'roots' must be an array.");
        var roots = rootsElement.EnumerateArray().Select(r => ReadRoot(r, id)).ToList();
        Expect(roots.Count is > 0 and <= 16, $"{id}: 1 to 16 roots are required.");

        var patterns = Strings(element, "patterns") ?? ["*"];
        Expect(patterns.Count is > 0 and <= 16 && patterns.All(IsValidPattern), $"{id}: invalid patterns.");
        var blocking = Strings(element, "blockingProcesses") ?? [];
        Expect(blocking.Count <= 8 && blocking.All(IsValidProcessName), $"{id}: invalid blocking process names.");

        var recursive = !element.TryGetProperty("recursive", out var r) || r.GetBoolean();
        var age = element.TryGetProperty("minimumAgeDays", out var a) ? a.GetInt32() : 0;
        Expect(age is >= 0 and <= 3650, $"{id}: minimumAgeDays must be 0–3650.");

        return new CleaningRule(id, name, risk, mode, roots, patterns, recursive, age, blocking);
    }

    private static RuleRoot ReadRoot(JsonElement element, string id)
    {
        Expect(element.ValueKind == JsonValueKind.Object, $"{id}: each root must be an object.");
        foreach (var property in element.EnumerateObject())
        {
            Expect(property.Name is "base" or "path", $"{id}: unknown root field '{property.Name}'.");
        }

        var baseValue = Enum<RuleBase>(element, "base", id);
        var path = String(element, "path") ?? throw new RuleFormatException($"{id}: a root has no path.");
        Expect(IsValidRelativePath(path), $"{id}: root path '{path}' must be relative, without '..' or wildcards.");
        return new RuleRoot(baseValue, path.Replace('/', '\\'));
    }

    internal static bool IsValidRelativePath(string path)
    {
        if (path.Length is 0 or > 260 || path.Any(char.IsControl) || path.IndexOfAny(Wildcards) >= 0 || path.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var normalized = path.Replace('/', '\\');
        if (normalized.StartsWith('\\') || Path.IsPathRooted(normalized))
        {
            return false;
        }

        var segments = normalized.Split('\\');
        return segments.All(static s => s.Length > 0 && s != "." && s != ".." && s.Trim() == s && !s.EndsWith('.'));
    }

    private static bool IsValidPattern(string pattern) =>
        pattern.Length is > 0 and <= 64 && pattern.IndexOfAny(['\\', '/', ':']) < 0 && !pattern.Any(char.IsControl) && pattern != "..";

    private static bool IsValidProcessName(string name) =>
        name.Length is > 0 and <= 64 && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.IndexOfAny(['\\', '/', ':', '*', '?']) < 0;

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static List<string>? Strings(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        Expect(value.ValueKind == JsonValueKind.Array, $"'{name}' must be an array.");
        return [.. value.EnumerateArray().Select(static v => v.GetString() ?? throw new RuleFormatException("Null string in array."))];
    }

    private static T Enum<T>(JsonElement element, string name, string id)
        where T : struct, Enum
    {
        var text = String(element, name);
        Expect(text is not null && !int.TryParse(text, out _) && System.Enum.TryParse<T>(text, ignoreCase: false, out var value) && System.Enum.IsDefined(value), $"{id}: invalid '{name}'.");
        return System.Enum.Parse<T>(text!);
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
        {
            throw new RuleFormatException(message);
        }
    }
}
