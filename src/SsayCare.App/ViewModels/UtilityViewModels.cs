using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.Tools;
using SsayCare.Client.Uninstall;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

public sealed record StoreAppRow(AppPackage Package, string Name, string Details);

/// <summary>
/// Store uygulamaları (ADR-0021 §9): yalnızca bu kullanıcı için kaldırılır; provisioned paketlere dokunulmaz.
/// Kaldırılan uygulama Microsoft Store'dan yeniden kurulabilir (kullanıcıya söylenir).
/// </summary>
public sealed partial class StoreAppsViewModel(IAppPackages packages, IDialogService dialogs) : ToolViewModel("toolbox.tab.store-apps")
{
    private List<StoreAppRow> _all = [];

    public ObservableCollection<StoreAppRow> Apps { get; } = [];

    [ObservableProperty]
    public partial string? Filter { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial StoreAppRow? SelectedApp { get; set; }

    public override Task OnShownAsync() => _all.Count == 0 ? LoadAsync() : Task.CompletedTask;

    [RelayCommand]
    private Task LoadAsync() => RunAsync(async () =>
    {
        var list = await Task.Run(packages.List);
        _all = [.. list.Select(static p => new StoreAppRow(p, p.DisplayName, $"{p.Publisher} · {p.Version}{(p.IsNonRemovable ? " · " + Loc.Get("toolbox.store.system") : string.Empty)}"))];
        ApplyFilter();
    });

    private bool CanRemove() => SelectedApp is { Package.IsNonRemovable: false } && !IsRunning;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync() => RunToolAsync(async ct =>
    {
        var app = SelectedApp!;
        if (!dialogs.Confirm(Loc.Format("toolbox.store.confirm", app.Name)))
        {
            return;
        }

        var error = await packages.RemoveAsync(app.Package, ct);
        Output = error is null ? Loc.Format("toolbox.store.removed", app.Name) : Loc.Format("toolbox.store.failed", app.Name, error);
        if (error is null)
        {
            _all.Remove(app);
            ApplyFilter();
        }
    });

    partial void OnFilterChanged(string? value) => ApplyFilter();

    protected override void OnRunningChanged() => RemoveCommand.NotifyCanExecuteChanged();

    private void ApplyFilter()
    {
        Apps.Clear();
        foreach (var app in _all.Where(a => string.IsNullOrWhiteSpace(Filter)
                     || a.Name.Contains(Filter, StringComparison.CurrentCultureIgnoreCase)
                     || a.Details.Contains(Filter, StringComparison.CurrentCultureIgnoreCase)))
        {
            Apps.Add(app);
        }
    }
}

/// <summary>Kilit bulucu ve Windows Sandbox (ADR-0021 §9). İkisi de yalnızca Windows'un kendi mekanizmalarını kullanır.</summary>
public sealed partial class UtilitiesViewModel(Func<IReadOnlyList<string>, IReadOnlyList<LockingProcess>> findLocks, SandboxLauncher sandbox, IDialogService dialogs)
    : ToolViewModel("toolbox.tab.utilities")
{
    public ObservableCollection<string> Lockers { get; } = [];

    public bool SandboxAvailable => sandbox.IsAvailable;

    public string SandboxText => Loc.Get(sandbox.IsAvailable ? "toolbox.sandbox.available" : "toolbox.sandbox.missing");

    [RelayCommand]
    private Task FindLocksAsync() => RunAsync(async () =>
    {
        var files = dialogs.PickFiles();
        if (files.Count == 0)
        {
            return;
        }

        var selected = files.Take(LockFinder.MaxFiles).ToList();
        var found = await Task.Run(() => findLocks(selected));
        Lockers.Clear();
        foreach (var p in found)
        {
            Lockers.Add(Loc.Format("toolbox.locks.item", p.Name, p.ProcessId, Loc.Get("toolbox.locks.type." + p.Type), p.Service ?? string.Empty));
        }

        Output = found.Count == 0 ? Loc.Get("toolbox.locks.none") : Loc.Format("toolbox.locks.found", found.Count);
    });

    [RelayCommand]
    private void LaunchSandbox() => Output = sandbox.Launch() ? null : Loc.Get("toolbox.sandbox.failed");

    [RelayCommand]
    private void OpenFeatures() => Output = sandbox.OpenWindowsFeatures() ? null : Loc.Get("toolbox.sandbox.failed");
}
