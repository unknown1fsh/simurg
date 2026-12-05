using System.Globalization;
using System.Resources;
using SsayCare.Core.Primitives;

namespace SsayCare.Localization;

/// <summary>
/// Engine'in dil bağımsız <see cref="LocalizedText"/> anahtarlarını kullanıcı diline çevirir (TR/EN).
/// Eksik anahtar sessizce yutulmaz: anahtarın kendisi gösterilir ve testler eksik anahtarları yakalar.
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Resources = new("SsayCare.Localization.Strings", typeof(Loc).Assembly);

    public static IReadOnlyList<CultureInfo> SupportedCultures { get; } = [new("en"), new("tr")];

    public static string Get(string key, CultureInfo? culture = null) =>
        Resources.GetString(key, culture ?? CultureInfo.CurrentUICulture) ?? key;

    public static bool Has(string key, CultureInfo culture) =>
        Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)?.GetString(key) is not null;

    public static string Format(string key, params object[] args) => Format(key, CultureInfo.CurrentUICulture, args);

    public static string Format(string key, CultureInfo culture, params object[] args)
    {
        var template = Get(key, culture);
        try
        {
            return string.Format(culture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public static string Text(LocalizedText text, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        culture ??= CultureInfo.CurrentUICulture;
        return Format(text.Key, culture, [.. text.Args.Select(a => Argument(a, culture))]);
    }

    private static string Argument(string arg, CultureInfo culture) =>
        LocalizedText.TryGetResourceKey(arg, out var key) ? Get(key, culture)
        : LocalizedText.TryGetTime(arg, out var time) ? time.ToLocalTime().ToString("g", culture)
        : LocalizedText.TryGetBytes(arg, out var bytes) ? Bytes(bytes, culture)
        : arg;

    /// <summary>Bayt miktarını kullanıcı kültüründe okunur biçime çevirir (1.024 tabanı, "1,8 GB").</summary>
    public static string Bytes(long bytes, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (Math.Abs(value) >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? string.Create(culture, $"{bytes:N0} {units[0]}")
            : string.Create(culture, $"{value:N1} {units[unit]}");
    }
}
