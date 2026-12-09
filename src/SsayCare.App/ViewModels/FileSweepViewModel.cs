using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.Duplicates;
using SsayCare.Client.FileSweep;
using SsayCare.Client.Rules;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

public sealed partial class SweepItemViewModel(SweepItem item) : ObservableObject
{
    public SweepItem Item { get; } = item;

    public string Path => Item.Path;

    public string Info { get; } = string.Join(" · ", new[]
    {
        item.IsDirectory ? null : Loc.Bytes(item.Size),
        item.Modified.ToLocalTime().ToString("d", CultureInfo.CurrentCulture),
        item.Detail is null ? null : Loc.Format("sweep.missing-target", item.Detail),
    }.OfType<string>());

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Dosya bulucu (ADR-0024 §4). Hiçbir öğe ön seçili değildir; kaldırma onay ister ve Geri Dönüşüm Kutusu'nadır.</summary>
public sealed partial class FileSweepViewModel(FileSweeper sweeper, IReadOnlyList<string> shortcutFolders, IDialogService dialogs) : ToolViewModel("sweep.tab")
{
    private const long Megabyte = 1024 * 1024;
    private SweepMode _scannedMode;

    public ObservableCollection<string> Folders { get; } = [];

    public ObservableCollection<SweepItemViewModel> Items { get; } = [];

    public IReadOnlyList<Choice<SweepMode>> Modes { get; } = [.. Enum.GetValues<SweepMode>().Select(static m => new Choice<SweepMode>(m, Loc.Get("sweep.mode." + m)))];

    public IReadOnlyList<int> MinimumSizes { get; } = [10, 50, 100, 500, 1000];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    [NotifyPropertyChangedFor(nameof(ModeText), nameof(UsesSize), nameof(UsesName))]
    public partial SweepMode Mode { get; set; }

    [ObservableProperty]
    public partial int MinimumSizeMb { get; set; } = 100;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ScanCommand))]
    public partial string? Name { get; set; }

    public string ModeText => Loc.Get("sweep.mode." + Mode + ".description");

    public bool UsesSize => Mode == SweepMode.LargeFiles;

    public bool UsesName => Mode == SweepMode.ByName;

    [RelayCommand]
    private void AddFolder()
    {
        if (dialogs.PickFolder() is not { } folder || Folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        if (!sweeper.IsAllowedRoot(folder))
        {
            Output = Loc.Format("sweep.protected", folder);
            return;
        }

        Folders.Add(folder);
        ScanCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ClearFolders()
    {
        Folders.Clear();
        ScanCommand.NotifyCanExecuteChanged();
    }

    private bool CanScan() =>
        !IsRunning && (Folders.Count > 0 || Mode == SweepMode.BrokenShortcuts) && (Mode != SweepMode.ByName || !string.IsNullOrWhiteSpace(Name));

    [RelayCommand(CanExecute = nameof(CanScan))]
    private Task ScanAsync() => RunToolAsync(async ct =>
    {
        var progress = new GuardedProgress<string>(path => Output = Loc.Format("toolbox.duplicates.scanning", path));
        var mode = Mode;
        var roots = mode == SweepMode.BrokenShortcuts ? [.. Folders, .. shortcutFolders] : Folders.ToList();
        var query = new SweepQuery(mode, roots, MinimumSizeMb * Megabyte, Name);
        Items.Clear();
        var found = await Task.Run(() => sweeper.Scan(query, progress, ct), ct);
        progress.Complete();
        _scannedMode = mode;
        foreach (var item in found)
        {
            Items.Add(new SweepItemViewModel(item));
        }

        Output = Loc.Format("sweep.done", found.Count, Loc.Bytes(found.Sum(static i => i.Size)));
    });

    private bool CanRemove() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync() => RunToolAsync(async ct =>
    {
        var selected = Items.Where(static i => i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Output = Loc.Get("toolbox.duplicates.select-first");
            return;
        }

        if (!dialogs.Confirm(Loc.Format("sweep.confirm", selected.Count, Loc.Bytes(selected.Sum(static i => i.Item.Size)))))
        {
            return;
        }

        int recycled = 0, skipped = 0;
        foreach (var row in selected)
        {
            ct.ThrowIfCancellationRequested();
            if (await Task.Run(() => sweeper.Remove(row.Item, _scannedMode), ct) == RemoveOutcome.Recycled)
            {
                recycled++;
                Items.Remove(row);
            }
            else
            {
                skipped++;
            }
        }

        Output = Loc.Format("toolbox.duplicates.removed", recycled, skipped);
    });

    [RelayCommand]
    private Task ExportAsync() => RunAsync(async () =>
    {
        if (Items.Count == 0 || dialogs.PickSaveFile("simurg-files.csv") is not { } path)
        {
            return;
        }

        var csv = new StringBuilder("path;bytes;modified\r\n");
        foreach (var item in Items.Select(static i => i.Item))
        {
            csv.Append(CultureInfo.InvariantCulture, $"\"{item.Path}\";{item.Size};{item.Modified:O}\r\n");
        }

        await File.WriteAllTextAsync(path, csv.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Output = Loc.Format("cli.written", path);
    });

    protected override void OnRunningChanged()
    {
        ScanCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>Temizliğin hiç dokunmayacağı klasör ve dosyalar (ADR-0024 §7).</summary>
public sealed partial class ExclusionsViewModel(ExclusionsStore store, IDialogService dialogs) : PageViewModel("exclusions.tab")
{
    public ObservableCollection<string> Paths { get; } = [];

    public override Task OnShownAsync() => ChangeAsync(static () => { });

    [RelayCommand]
    private Task AddFolderAsync() => dialogs.PickFolder() is { } folder ? ChangeAsync(() => store.Add(folder)) : Task.CompletedTask;

    [RelayCommand]
    private Task AddFilesAsync() => ChangeAsync(() =>
    {
        foreach (var file in dialogs.PickFiles())
        {
            store.Add(file);
        }
    });

    [RelayCommand]
    private Task RemoveAsync(string path) => ChangeAsync(() => store.Remove(path));

    private Task ChangeAsync(Action change) => RunAsync(() =>
    {
        change();
        Paths.Clear();
        foreach (var path in store.Load())
        {
            Paths.Add(path);
        }

        return Task.CompletedTask;
    });
}
