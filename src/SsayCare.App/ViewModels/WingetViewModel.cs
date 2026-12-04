using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.Settings;
using SsayCare.Client.Updates;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Uygulama güncellemeleri (CLAUDE.md §6.7): winget kullanıcı yetkisiyle bu süreçte çalışır. Liste yalnızca kullanıcı
/// "Denetle" dediğinde alınır (ağ erişimi kullanıcı tetiklemeli); hiçbir paket kendiliğinden seçili gelmez.
/// </summary>
public sealed partial class WingetViewModel(WingetUpdater winget, ISettingsStore settings, IDialogService dialogs) : ToolViewModel("updates.tab.apps")
{
    public ObservableCollection<WingetPackageViewModel> Packages { get; } = [];

    public ObservableCollection<string> Results { get; } = [];

    public string? ExclusionSummary => settings.Current.WingetExclusions.Count == 0
        ? null
        : Loc.Format("updates.apps.exclusions", string.Join(", ", settings.Current.WingetExclusions));

    public override Task OnShownAsync()
    {
        if (!winget.IsAvailable)
        {
            Output = Loc.Get("updates.apps.unavailable");
        }

        return Task.CompletedTask;
    }

    private bool CanStart() => !IsRunning && winget.IsAvailable;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task CheckAsync() => RunToolAsync(async ct =>
    {
        Output = Loc.Get("updates.apps.checking");
        var list = await winget.ListAsync(settings.Current.WingetExclusions, ct);
        Packages.Clear();
        Results.Clear();
        foreach (var package in list)
        {
            Packages.Add(new WingetPackageViewModel(package));
        }

        Output = list.Count == 0 ? Loc.Get("updates.apps.none") : Loc.Format("updates.apps.count", list.Count);
    });

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task UpgradeAsync() => RunToolAsync(async ct =>
    {
        var selected = Packages.Where(static p => p.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Output = Loc.Get("updates.apps.select-first");
            return;
        }

        if (!dialogs.Confirm(Loc.Format("updates.apps.confirm", selected.Count)))
        {
            return;
        }

        Results.Clear();
        foreach (var package in selected)
        {
            ct.ThrowIfCancellationRequested();
            Output = Loc.Format("updates.apps.upgrading", package.Name);
            var lines = new GuardedProgress<string>(line => Output = line);
            var result = await winget.UpgradeAsync(package.Package, lines, ct);
            lines.Complete();
            Results.Add(Loc.Format("updates.apps.line", package.Name, Loc.Get("updates.apps.outcome." + result.Outcome)));
            if (result.Outcome != WingetUpgradeOutcome.Failed)
            {
                Packages.Remove(package);
            }
        }

        Output = Loc.Get("updates.apps.done");
    });

    [RelayCommand]
    private void Exclude(WingetPackageViewModel? package)
    {
        if (package is null)
        {
            return;
        }

        settings.Update(s => s.WithWingetExclusions(s.WingetExclusions.Append(package.Id)));
        Packages.Remove(package);
        Output = Loc.Format("updates.apps.excluded", package.Name);
        OnPropertyChanged(nameof(ExclusionSummary));
    }

    [RelayCommand]
    private void ClearExclusions()
    {
        settings.Update(static s => s.WithWingetExclusions([]));
        OnPropertyChanged(nameof(ExclusionSummary));
    }

    protected override void OnRunningChanged()
    {
        CheckCommand.NotifyCanExecuteChanged();
        UpgradeCommand.NotifyCanExecuteChanged();
    }
}

public sealed partial class WingetPackageViewModel(WingetUpgrade package) : ObservableObject
{
    public WingetUpgrade Package { get; } = package;

    public string Name { get; } = package.Name;

    public string Id { get; } = package.Id;

    public string Versions { get; } = $"{package.InstalledVersion} → {package.AvailableVersion}";

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
