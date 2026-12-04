using System.Globalization;
using SsayCare.Localization;

namespace SsayCare.Client;

/// <summary>Yalnızca arayüz dili değişir; tarih/sayı biçimi kullanıcının bölge ayarında kalır (CLAUDE.md §8).</summary>
public static class UiCulture
{
    /// <param name="language">"" = Windows dilini izle; aksi hâlde desteklenen bir dil kodu ("tr", "en").</param>
    public static void Apply(string language)
    {
        var culture = Loc.SupportedCultures.FirstOrDefault(c => string.Equals(c.Name, language, StringComparison.OrdinalIgnoreCase));
        if (culture is null)
        {
            return;
        }

        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
