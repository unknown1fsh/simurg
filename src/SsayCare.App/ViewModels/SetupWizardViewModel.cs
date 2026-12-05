using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.Client;
using SsayCare.Client.Settings;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>Seçim kartı: her dil kendi dilinde yazılır, çünkü kullanıcı henüz arayüz dilini seçmedi.</summary>
public sealed record LanguageOption(string Code, string NativeName, string Action, bool IsSuggested);

public enum SetupPage
{
    Language,
    Preferences,
    Preparing,
}

public enum SetupStepState
{
    Pending,
    Running,
    Done,
    Warning,
}

/// <summary>Arayüz dilinde metin; örnek, oluşturulduğu andaki dili değil her okumada geçerli dili kullanır.</summary>
public sealed class SetupText
{
    public string this[string key] => Loc.Get(key);
}

public sealed partial class SetupStepViewModel(string title) : ObservableObject
{
    public string Title { get; } = title;

    [ObservableProperty]
    public partial SetupStepState State { get; set; }

    [ObservableProperty]
    public partial string? Detail { get; set; }
}

/// <summary>
/// İlk açılış sihirbazı: dil → tercihler → hazırlık. Ana pencere sihirbaz bitmeden açılmaz. Tercihler yalnızca
/// "Devam"da kaydedilir; sihirbaz yarıda kapatılırsa hiçbir şey yazılmaz ve bir sonraki açılışta yeniden sorulur.
/// Hazırlık adımları yalnızca okur (motor durumu, Sistem Koruması, PC Kontrolü): temizlik ya da sistem değişikliği yapılmaz.
/// Bir adım başarısız olursa uyarı olarak gösterilir, kurulum durmaz: Simurg motorsuz da açılabilir.
/// </summary>
public sealed partial class SetupWizardViewModel : ObservableObject
{
    private static readonly CultureInfo English = new("en");
    private static readonly CultureInfo Turkish = new("tr");

    private readonly ISettingsStore _store;
    private readonly IStartupRegistration _startup;
    private readonly IEngineGateway _engine;
    private readonly Func<bool> _startTray;
    private readonly Action<string> _applyLanguage;

    /// <param name="applyLanguage">Arayüz dilini değiştirir (uygulamada <see cref="UiCulture.Apply"/>); sonraki sayfalar o dilde yazılır.</param>
    public SetupWizardViewModel(
        ISettingsStore store,
        IStartupRegistration startup,
        IEngineGateway engine,
        Func<bool> startTray,
        Action<string> applyLanguage,
        CultureInfo windowsLanguage)
    {
        _store = store;
        _startup = startup;
        _engine = engine;
        _startTray = startTray;
        _applyLanguage = applyLanguage;

        var current = store.Current;
        var suggested = current.Language.Length > 0
            ? current.Language
            : string.Equals(windowsLanguage.TwoLetterISOLanguageName, "tr", StringComparison.OrdinalIgnoreCase) ? "tr" : "en";
        LanguageOptions =
        [
            new("en", "English", Loc.Get("language-picker.continue", English), suggested == "en"),
            new("tr", "Türkçe", Loc.Get("language-picker.continue", Turkish), suggested == "tr"),
        ];

        // Daha önce Ayarlar'da seçilmiş değerler korunur; ilk kurulumda önerilen varsayılanlar.
        var fresh = !current.SetupCompleted && current == new AppSettings();
        ShowFloatingButton = current.FloatingButton.Visible;
        StartWithWindows = fresh || startup.IsEnabled;
        ResourceAlerts = current.ResourceAlerts.Enabled;
        ExpertMode = current.ExpertMode;
    }

    /// <summary>Kurulum sihirbazı tamamlanmadıysa ana pencereden önce gösterilir.</summary>
    public static bool IsNeeded(AppSettings settings) => !settings.SetupCompleted;

    public IReadOnlyList<LanguageOption> LanguageOptions { get; }

    // Dil sayfası iki dilde birlikte yazılır.
    public string LanguageTitleEnglish { get; } = Loc.Get("language-picker.title", English);

    public string LanguageTitleTurkish { get; } = Loc.Get("language-picker.title", Turkish);

    public string LanguageHintEnglish { get; } = Loc.Get("language-picker.hint", English);

    public string LanguageHintTurkish { get; } = Loc.Get("language-picker.hint", Turkish);

    /// <summary>
    /// Sonraki sayfaların metinleri, seçilen dilde: XAML <c>{Binding Text[setup.prefs.title]}</c>. Dil seçilince yeni örnek
    /// yayılır ve tüm bağlamalar yeniden okunur.
    /// </summary>
    [ObservableProperty]
    public partial SetupText Text { get; set; } = new();

    public string PreparingTitle => IsReady ? Loc.Get("setup.ready.title") : Loc.Get("setup.prepare.title");

    public string? ReadyNote => IsReady && HasWarnings ? Loc.Get("setup.ready.warn") : null;

    public ObservableCollection<SetupStepViewModel> Steps { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLanguagePage), nameof(IsPreferencesPage), nameof(IsPreparingPage), nameof(IsWorking))]
    public partial SetupPage Page { get; set; }

    public bool IsLanguagePage => Page == SetupPage.Language;

    public bool IsPreferencesPage => Page == SetupPage.Preferences;

    public bool IsPreparingPage => Page == SetupPage.Preparing;

    /// <summary>Seçilen dil kodu; dil sayfası geçilmeden <c>null</c>.</summary>
    [ObservableProperty]
    public partial string? Language { get; set; }

    [ObservableProperty]
    public partial bool ShowFloatingButton { get; set; }

    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

    [ObservableProperty]
    public partial bool ResourceAlerts { get; set; }

    [ObservableProperty]
    public partial bool ExpertMode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreparingTitle), nameof(ReadyNote), nameof(IsWorking))]
    public partial bool IsReady { get; set; }

    /// <summary>Hazırlık adımları sürüyor (başlat düğmesi yerine ilerleme çubuğu).</summary>
    public bool IsWorking => Page == SetupPage.Preparing && !IsReady;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadyNote))]
    public partial bool HasWarnings { get; set; }

    /// <summary>Hazırlıktaki ilk PC Kontrolü; Kontrol Paneli bunu eski kayıtlı skor yerine gösterir.</summary>
    public HealthResult? FirstCheck { get; private set; }

    /// <summary>Kullanıcı "Simurg'u başlat"a bastı; pencere seçim yapılmadan kapatılırsa <c>false</c> kalır.</summary>
    public bool Completed { get; private set; }

    public event EventHandler? Finished;

    [RelayCommand]
    private void ChooseLanguage(string code)
    {
        if (!LanguageOptions.Any(o => o.Code == code))
        {
            return;
        }

        _applyLanguage(code);
        Language = code;
        Text = new SetupText();
        OnPropertyChanged(nameof(PreparingTitle));
        Page = SetupPage.Preferences;
    }

    [RelayCommand]
    private void Back() => Page = SetupPage.Language;

    [RelayCommand]
    private async Task ContinueAsync()
    {
        if (Language is null)
        {
            return;
        }

        Page = SetupPage.Preparing;
        await RunStepAsync("setup.step.settings", SaveSettings).ConfigureAwait(true);
        await RunStepAsync("setup.step.engine", ConnectAsync).ConfigureAwait(true);
        await RunStepAsync("setup.step.protection", CheckProtectionAsync).ConfigureAwait(true);
        await RunStepAsync("setup.step.health", CheckHealthAsync).ConfigureAwait(true);
        await RunStepAsync("setup.step.tray", StartTray).ConfigureAwait(true);
        IsReady = true;
    }

    [RelayCommand]
    private void Start()
    {
        if (!IsReady)
        {
            return;
        }

        Completed = true;
        Finished?.Invoke(this, EventArgs.Empty);
    }

    private async Task RunStepAsync(string titleKey, Func<Task<StepOutcome>> work)
    {
        var step = new SetupStepViewModel(Loc.Get(titleKey)) { State = SetupStepState.Running };
        Steps.Add(step);
        StepOutcome outcome;
        try
        {
            outcome = await work().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            outcome = StepOutcome.Failed(ErrorText.For(ex));
        }

        step.Detail = outcome.Detail;
        step.State = outcome.Warning ? SetupStepState.Warning : SetupStepState.Done;
        HasWarnings |= outcome.Warning;
    }

    private Task RunStepAsync(string titleKey, Func<StepOutcome> work) => RunStepAsync(titleKey, () => Task.FromResult(work()));

    private StepOutcome SaveSettings()
    {
        // Run anahtarı ayardan önce yazılır (SettingsViewModel ile aynı kural): kayıt başarısızsa ayar yalan söylemez.
        try
        {
            _startup.SetEnabled(StartWithWindows);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            Save(_startup.IsEnabled);
            return StepOutcome.Failed(ErrorText.For(ex));
        }

        Save(StartWithWindows);
        return StepOutcome.Ok(Loc.Get("setup.step.settings.done"));
    }

    private void Save(bool startup) => _store.Update(s => s with
    {
        Language = Language!,
        LanguageChosen = true,
        SetupCompleted = true,
        ExpertMode = ExpertMode,
        StartWithWindows = startup,
        FloatingButton = s.FloatingButton with { Visible = ShowFloatingButton },
        ResourceAlerts = s.ResourceAlerts with { Enabled = ResourceAlerts },
    });

    private async Task<StepOutcome> ConnectAsync()
    {
        var status = await _engine.SendAsync<EngineStatusResult>(new GetEngineStatusCommand(), null, CancellationToken.None).ConfigureAwait(true);
        // "0.1.2+<commit>": kullanıcıya yalnızca sürüm gösterilir, derleme kimliği değil.
        var version = status.EngineVersion.Split('+', 2)[0];
        return StepOutcome.Ok(Loc.Format("setup.step.engine.done", version));
    }

    private async Task<StepOutcome> CheckProtectionAsync()
    {
        var status = (await _engine.SendAsync<RestorePointStatusResult>(new GetRestorePointStatusCommand(), null, CancellationToken.None).ConfigureAwait(true)).Status;
        return status.ProtectionEnabled ? StepOutcome.Ok(Loc.Get("setup.step.protection.on")) : new StepOutcome(Loc.Get("setup.step.protection.off"), Warning: true);
    }

    private async Task<StepOutcome> CheckHealthAsync()
    {
        var result = await _engine.SendAsync<HealthResult>(new GetHealthCommand(), null, CancellationToken.None).ConfigureAwait(true);
        FirstCheck = result;
        return StepOutcome.Ok(Loc.Format("setup.step.health.done", result.Score.Value));
    }

    private StepOutcome StartTray() => _startTray() ? StepOutcome.Ok(Loc.Get("setup.step.tray.done")) : new StepOutcome(Loc.Get("setup.step.tray.failed"), Warning: true);

    private sealed record StepOutcome(string? Detail, bool Warning = false)
    {
        public static StepOutcome Ok(string? detail = null) => new(detail);

        public static StepOutcome Failed(string reason) => new(Loc.Format("setup.step.failed", reason), Warning: true);
    }
}
