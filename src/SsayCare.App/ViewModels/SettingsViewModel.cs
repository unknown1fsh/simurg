using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.Client;
using SsayCare.Client.Monitoring;
using SsayCare.Client.Settings;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

public sealed record Choice<T>(T Value, string Text);

/// <summary>Ayarlar: değişiklikler anında kaydedilir; dil değişikliği yeniden başlatmada uygulanır (açıkça söylenir).</summary>
public sealed partial class SettingsViewModel : PageViewModel
{
    private readonly ISettingsStore _store;
    private readonly IStartupRegistration _startup;
    private readonly string _languageAtStart;
    private bool _loading;

    public SettingsViewModel(ISettingsStore store, IStartupRegistration startup)
        : base("nav.settings")
    {
        _store = store;
        _startup = startup;
        _languageAtStart = store.Current.Language;
        Load(store.Current);

        // Tray süreci de yazar (yüzen buton aç/kapa, konum): sayfa güncel değeri gösterir.
        store.Changed += (_, s) => Load(s);
    }

    /// <summary>Kaydırıcı sınırları <c>double</c> olmalı: <c>x:Static</c> ile int sabit verilirse WPF şablonu yüklerken reddeder.</summary>
    public static double FabMinSize => FloatingButtonSettings.MinSize;

    public static double FabMaxSize => FloatingButtonSettings.MaxSize;

    public static double AlertMinCpu => ResourceAlertSettings.MinCpuPercent;

    public static double AlertMinMinutes => ResourceAlertSettings.MinMinutes;

    public static double AlertMinMemory => ResourceAlertSettings.MinMemoryMegabytes;

    public IReadOnlyList<Choice<string>> Languages { get; } =
    [
        new(string.Empty, Loc.Get("settings.theme.system")),
        new("tr", "Türkçe"),
        new("en", "English"),
    ];

    public IReadOnlyList<Choice<ThemePreference>> Themes { get; } =
    [
        new(ThemePreference.System, Loc.Get("settings.theme.system")),
        new(ThemePreference.Light, Loc.Get("settings.theme.light")),
        new(ThemePreference.Dark, Loc.Get("settings.theme.dark")),
    ];

    [ObservableProperty]
    public partial string Language { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ThemePreference Theme { get; set; }

    [ObservableProperty]
    public partial bool ExpertMode { get; set; }

    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

    [ObservableProperty]
    public partial bool FabVisible { get; set; }

    [ObservableProperty]
    public partial int FabSize { get; set; }

    [ObservableProperty]
    public partial double FabIdleOpacity { get; set; }

    [ObservableProperty]
    public partial bool FabSnap { get; set; }

    [ObservableProperty]
    public partial bool FabPeek { get; set; }

    [ObservableProperty]
    public partial bool FabHideInFullScreen { get; set; }

    [ObservableProperty]
    public partial bool AlertsEnabled { get; set; }

    [ObservableProperty]
    public partial int AlertCpuPercent { get; set; }

    [ObservableProperty]
    public partial int AlertMinutes { get; set; }

    [ObservableProperty]
    public partial int AlertMemoryMegabytes { get; set; }

    [ObservableProperty]
    public partial bool ChangeGuard { get; set; }

    [ObservableProperty]
    public partial string? LanguageNotice { get; set; }

    [RelayCommand]
    private void ResetButtonPosition() =>
        _store.Update(s => s with { FloatingButton = s.FloatingButton with { Position = null } });

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName is nameof(LanguageNotice) or nameof(IsBusy) or nameof(StatusText) or nameof(ErrorText))
        {
            return;
        }

        if (e.PropertyName == nameof(StartWithWindows))
        {
            // Run anahtarı ayardan önce yazılır: kayıt başarısızsa ayar yalan söylemez.
            try
            {
                _startup.SetEnabled(StartWithWindows);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
            {
                ErrorText = Client.ErrorText.For(ex);
                _loading = true;
                StartWithWindows = _startup.IsEnabled;
                _loading = false;
            }
        }

        LanguageNotice = Language != _languageAtStart ? Loc.Get("settings.language.restart") : null;
        _store.Update(s => s with
        {
            Language = Language,
            Theme = Theme,
            ExpertMode = ExpertMode,
            StartWithWindows = StartWithWindows,
            ChangeGuard = ChangeGuard,
            FloatingButton = s.FloatingButton with
            {
                Visible = FabVisible,
                Size = FabSize,
                IdleOpacity = FabIdleOpacity,
                SnapToEdge = FabSnap,
                PeekAtEdge = FabPeek,
                HideInFullScreen = FabHideInFullScreen,
            },
            ResourceAlerts = new ResourceAlertSettings
            {
                Enabled = AlertsEnabled,
                CpuPercent = AlertCpuPercent,
                Minutes = AlertMinutes,
                MemoryMegabytes = AlertMemoryMegabytes,
            }.Normalized(),
        });
    }

    private void Load(AppSettings s)
    {
        _loading = true;
        Language = s.Language;
        Theme = s.Theme;
        ExpertMode = s.ExpertMode;
        StartWithWindows = _startup.IsEnabled;
        ChangeGuard = s.ChangeGuard;
        FabVisible = s.FloatingButton.Visible;
        FabSize = s.FloatingButton.Size;
        FabIdleOpacity = s.FloatingButton.IdleOpacity;
        FabSnap = s.FloatingButton.SnapToEdge;
        FabPeek = s.FloatingButton.PeekAtEdge;
        FabHideInFullScreen = s.FloatingButton.HideInFullScreen;
        var alerts = s.ResourceAlerts.Normalized();
        AlertsEnabled = alerts.Enabled;
        AlertCpuPercent = alerts.CpuPercent;
        AlertMinutes = alerts.Minutes;
        AlertMemoryMegabytes = alerts.MemoryMegabytes;
        _loading = false;
    }
}
