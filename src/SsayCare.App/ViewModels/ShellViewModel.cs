using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SsayCare.App.Services;
using SsayCare.Client;
using SsayCare.Client.Settings;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <param name="Symbol">WPF-UI <c>SymbolRegular</c> adı (ör. "Home24").</param>
public sealed record NavItem(string Title, string Symbol, PageViewModel Page);

/// <summary>Ana pencere: sol navigasyon (CLAUDE.md §8 sırası) ve Engine bağlantı durumu.</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly IEngineGateway _engine;

    public ShellViewModel(
        IEngineGateway engine,
        DashboardViewModel dashboard,
        PageViewModel cleaning,
        MaintenancePageViewModel optimization,
        PageViewModel privacy,
        PageViewModel security,
        PageViewModel updates,
        PageViewModel monitoring,
        PageViewModel toolbox,
        HistoryViewModel history,
        SettingsViewModel settings)
    {
        _engine = engine;
        Items =
        [
            new(dashboard.Title, "Home24", dashboard),
            new(cleaning.Title, "Broom24", cleaning),
            new(optimization.Title, "Rocket24", optimization),
            new(privacy.Title, "ShieldLock24", privacy),
            new(security.Title, "Shield24", security),
            new(updates.Title, "ArrowSync24", updates),
            new(monitoring.Title, "DataLine24", monitoring),
            new(toolbox.Title, "Toolbox24", toolbox),
            new(history.Title, "History24", history),
        ];
        FooterItems = [new(settings.Title, "Settings24", settings)];
        SelectedItem = Items[0];
        _engine.StateChanged += (_, _) => UpdateEngineBanner();
    }

    public ObservableCollection<NavItem> Items { get; }

    public ObservableCollection<NavItem> FooterItems { get; }

    [ObservableProperty]
    public partial NavItem? SelectedItem { get; set; }

    [ObservableProperty]
    public partial string? EngineBanner { get; set; }

    public void Navigate(PageViewModel page)
    {
        SelectedItem = Items.Concat(FooterItems).FirstOrDefault(i => i.Page == page) ?? SelectedItem;
    }

    partial void OnSelectedItemChanging(NavItem? value) => SelectedItem?.Page.OnHidden();

    /// <summary>Ana pencere küçültülünce ya da gizlenince görünen sayfa da gizlenmiş sayılır.</summary>
    public void SetWindowVisible(bool visible)
    {
        if (visible)
        {
            _ = SelectedItem?.Page.OnShownAsync();
        }
        else
        {
            SelectedItem?.Page.OnHidden();
        }
    }

    partial void OnSelectedItemChanged(NavItem? value)
    {
        if (value is not null)
        {
            _ = value.Page.OnShownAsync();
        }
    }

    private void UpdateEngineBanner() =>
        EngineBanner = _engine.State == EngineConnectionState.Unavailable ? Loc.Get("error.engine.unavailable") : null;
}
