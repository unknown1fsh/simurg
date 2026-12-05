using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SsayCare.Core.Primitives;

namespace SsayCare.Rules;

/// <summary>
/// Bakım profili (ADR-0021 §5): yalnızca eylem kimlikleri listesi. Yetki taşımaz; her eylem Engine'de whitelist, kapsam
/// ve risk denetiminden yeniden geçer. Çalıştırıcı yalnızca varsayılan seçimleri ve yalnızca Low ve altı eylemleri uygular.
/// </summary>
/// <param name="Name">Özel profilin adı; yerleşik profillerde null (ad <c>profile.{Id}</c> kaynağından gelir).</param>
public sealed record MaintenanceProfile(string Id, string? Name, IReadOnlyList<ActionId> Actions)
{
    public bool IsBuiltIn => Name is null;

    public string NameKey => "profile." + Id;
}

public static partial class MaintenanceProfiles
{
    public const int CurrentVersion = 1;
    public const int MaxBytes = 256 * 1024;
    public const int MaxProfiles = 32;
    public const int MaxActions = 64;
    public const int MaxNameLength = 64;

    public const string Safe = "safe";
    public const string Balanced = "balanced";
    public const string Gamer = "gamer";
    public const string Developer = "developer";

    private static readonly string[] QuickClean =
    [
        "cleaning.system.user-temp", "cleaning.system.thumbnail-cache", "cleaning.system.shader-cache",
        "cleaning.system.user-error-reports", "cleaning.browser.cache",
    ];

    /// <summary>
    /// Yerleşik profiller. Optimizasyon eylemlerinin bulguları varsayılan seçili değildir: profilde yer almaları onları
    /// yalnızca "gözden geçirilecek" listesine koyar, kendiliğinden hiçbir ayar değişmez.
    /// </summary>
    public static IReadOnlyList<MaintenanceProfile> BuiltIn { get; } =
    [
        Profile(Safe, QuickClean),
        Profile(Balanced, [.. QuickClean, "cleaning.apps", "cleaning.system.windows-temp", "cleaning.system.error-reports", "optimization.startup.user"]),
        Profile(Gamer, [.. QuickClean, "cleaning.apps", "optimization.tweaks.user", "optimization.tweaks.gpu-scheduling", "optimization.startup.user"]),
        Profile(Developer, [.. QuickClean, "cleaning.developer.caches", "cleaning.developer.artifacts"]),
    ];

    public static bool IsValidId(string id) => IdPattern().IsMatch(id);

    /// <summary>Özel profil dosyasını katı okur: bilinmeyen alan, yerleşik kimlikle çakışma ya da sınır aşımı dosyayı reddeder.</summary>
    public static IReadOnlyList<MaintenanceProfile> Read(ReadOnlySpan<byte> json)
    {
        if (json.Length > MaxBytes)
        {
            throw new RuleFormatException($"Profile file is larger than {MaxBytes} bytes.");
        }

        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, MaxDepth = 6 });
            using var document = JsonDocument.ParseValue(ref reader);
            return ReadRoot(document.RootElement);
        }
        catch (JsonException ex)
        {
            throw new RuleFormatException("Profile file is not valid JSON: " + ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new RuleFormatException("Profile file has a value of the wrong type: " + ex.Message);
        }
    }

    public static IReadOnlyList<MaintenanceProfile> Read(string json) => Read(Encoding.UTF8.GetBytes(json ?? string.Empty));

    public static string Write(IReadOnlyList<MaintenanceProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", CurrentVersion);
            writer.WriteStartArray("profiles");
            foreach (var profile in profiles.Where(static p => !p.IsBuiltIn))
            {
                writer.WriteStartObject();
                writer.WriteString("id", profile.Id);
                writer.WriteString("name", profile.Name);
                writer.WriteStartArray("actions");
                foreach (var action in profile.Actions)
                {
                    writer.WriteStringValue(action.Value);
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        var json = Encoding.UTF8.GetString(stream.ToArray());
        _ = Read(json); // Yazılan dosya okunamıyorsa hiç yazılmamalı.
        return json;
    }

    private static List<MaintenanceProfile> ReadRoot(JsonElement root)
    {
        Expect(root.ValueKind == JsonValueKind.Object, "The root must be an object.");
        foreach (var property in root.EnumerateObject())
        {
            Expect(property.Name is "version" or "profiles", $"Unknown field '{property.Name}'.");
        }

        Expect(root.TryGetProperty("version", out var version) && version.GetInt32() == CurrentVersion, $"Version must be {CurrentVersion}.");
        Expect(root.TryGetProperty("profiles", out var profiles) && profiles.ValueKind == JsonValueKind.Array, "'profiles' must be an array.");
        Expect(profiles.GetArrayLength() <= MaxProfiles, $"At most {MaxProfiles} profiles are allowed.");

        var list = new List<MaintenanceProfile>();
        var ids = new HashSet<string>(BuiltIn.Select(static p => p.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var element in profiles.EnumerateArray())
        {
            Expect(element.ValueKind == JsonValueKind.Object, "Each profile must be an object.");
            foreach (var property in element.EnumerateObject())
            {
                Expect(property.Name is "id" or "name" or "actions", $"Unknown profile field '{property.Name}'.");
            }

            var id = element.TryGetProperty("id", out var idElement) ? idElement.GetString() ?? string.Empty : string.Empty;
            Expect(IsValidId(id), $"Profile id '{id}' must be 1-32 lowercase letters, digits or '-'.");
            Expect(ids.Add(id), $"Profile id '{id}' is a duplicate or a built-in profile.");

            var name = element.TryGetProperty("name", out var nameElement) ? nameElement.GetString()?.Trim() ?? string.Empty : string.Empty;
            Expect(name.Length is > 0 and <= MaxNameLength && !name.Any(char.IsControl), $"Profile '{id}' needs a name of 1-{MaxNameLength} printable characters.");

            Expect(element.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array, $"Profile '{id}' needs an 'actions' array.");
            Expect(actions.GetArrayLength() is > 0 and <= MaxActions, $"Profile '{id}' needs 1-{MaxActions} actions.");
            var actionIds = new List<ActionId>();
            foreach (var action in actions.EnumerateArray())
            {
                var value = action.GetString() ?? string.Empty;
                ActionId parsed;
                try
                {
                    parsed = new ActionId(value);
                }
                catch (ArgumentException)
                {
                    throw new RuleFormatException($"Profile '{id}' has an invalid action id '{value}'.");
                }

                if (!actionIds.Contains(parsed))
                {
                    actionIds.Add(parsed);
                }
            }

            list.Add(new MaintenanceProfile(id, name, actionIds));
        }

        return list;
    }

    private static MaintenanceProfile Profile(string id, IEnumerable<string> actions) =>
        new(id, null, [.. actions.Distinct(StringComparer.Ordinal).Select(static a => new ActionId(a))]);

    private static void Expect(bool condition, string message)
    {
        if (!condition)
        {
            throw new RuleFormatException(message);
        }
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,31}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
