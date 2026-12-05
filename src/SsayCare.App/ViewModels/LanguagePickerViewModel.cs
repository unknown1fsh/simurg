using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using SsayCare.Client.Settings;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>Seçim kartı: her dil kendi dilinde yazılır, çünkü kullanıcı henüz arayüz dilini seçmedi.</summary>
public sealed record LanguageOption(string Code, string NativeName, string Action, bool IsSuggested);

/// <summary>
/// İlk açılışta dil seçimi. Pencere seçim yapılana kadar her iki dili birlikte gösterir; seçim ayarlara yazılır ve
/// bir daha sorulmaz (Ayarlar'dan değiştirilebilir).
/// </summary>
public sealed partial class LanguagePickerViewModel
{
    private static readonly CultureInfo English = new("en");
    private static readonly CultureInfo Turkish = new("tr");

    private readonly ISettingsStore _store;

    public LanguagePickerViewModel(ISettingsStore store, CultureInfo windowsLanguage)
    {
        _store = store;
        var suggested = string.Equals(windowsLanguage.TwoLetterISOLanguageName, "tr", StringComparison.OrdinalIgnoreCase) ? "tr" : "en";
        Options =
        [
            new("en", "English", Loc.Get("language-picker.continue", English), suggested == "en"),
            new("tr", "Türkçe", Loc.Get("language-picker.continue", Turkish), suggested == "tr"),
        ];
    }

    /// <summary>Kullanıcı açıkça bir dil seçmediyse sorulur. Eski sürümlerde dili elle seçmiş olanlara yeniden sorulmaz.</summary>
    public static bool IsNeeded(AppSettings settings) => !settings.LanguageChosen && settings.Language.Length == 0;

    public IReadOnlyList<LanguageOption> Options { get; }

    public string TitleEnglish { get; } = Loc.Get("language-picker.title", English);

    public string TitleTurkish { get; } = Loc.Get("language-picker.title", Turkish);

    public string HintEnglish { get; } = Loc.Get("language-picker.hint", English);

    public string HintTurkish { get; } = Loc.Get("language-picker.hint", Turkish);

    /// <summary>Seçilen dil kodu; pencere seçim yapılmadan kapatılırsa <c>null</c> kalır.</summary>
    public string? Chosen { get; private set; }

    public event EventHandler? Completed;

    [RelayCommand]
    private void Choose(string code)
    {
        if (!Options.Any(o => o.Code == code))
        {
            return;
        }

        _store.Update(s => s with { Language = code, LanguageChosen = true });
        Chosen = code;
        Completed?.Invoke(this, EventArgs.Empty);
    }
}
