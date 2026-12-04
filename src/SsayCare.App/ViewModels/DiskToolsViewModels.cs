using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.DiskMap;
using SsayCare.Client.Duplicates;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Disk haritası (ADR-0020 §5): kullanıcı yetkisiyle salt okuma taraması ve treemap. Hiçbir şey silinmez; amaç yer
/// kaplayanı göstermektir.
/// </summary>
public sealed partial class DiskMapViewModel(DiskScanner scanner, Func<IReadOnlyList<string>> fixedDrives, IDialogService dialogs)
    : ToolViewModel("toolbox.tab.disk-map")
{
    public const double MapWidth = 880;
    public const double MapHeight = 420;
    private const int ShownLargestFiles = 50;

    public ObservableCollection<string> Roots { get; } = [];

    public ObservableCollection<DiskTileViewModel> Tiles { get; } = [];

    public ObservableCollection<string> LargestFiles { get; } = [];

    [ObservableProperty]
    public partial string? SelectedRoot { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpCommand))]
    public partial DiskNode? Current { get; set; }

    [ObservableProperty]
    public partial string? Location { get; set; }

    public override Task OnShownAsync()
    {
        if (Roots.Count == 0)
        {
            foreach (var root in fixedDrives())
            {
                Roots.Add(root);
            }

            SelectedRoot = Roots.FirstOrDefault();
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private void PickFolder()
    {
        if (dialogs.PickFolder() is { } folder)
        {
            if (!Roots.Contains(folder, StringComparer.OrdinalIgnoreCase))
            {
                Roots.Add(folder);
            }

            SelectedRoot = folder;
        }
    }

    private bool CanStart() => !IsRunning && SelectedRoot is not null;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task ScanAsync() => RunToolAsync(async ct =>
    {
        var root = SelectedRoot!;
        var progress = new GuardedProgress<string>(path => Output = Loc.Format("toolbox.disk-map.scanning", path));
        var result = await Task.Run(() => scanner.Scan(root, progress, ct), ct);
        progress.Complete();
        _parents.Clear();
        Show(result.Root);
        LargestFiles.Clear();
        foreach (var file in result.LargestFiles.Take(ShownLargestFiles))
        {
            LargestFiles.Add($"{Loc.Bytes(file.Size),10}  {file.Path}");
        }

        Output = Loc.Format("toolbox.disk-map.done", Loc.Bytes(result.Root.Size), result.Root.FileCount, result.Duration.TotalSeconds, result.Inaccessible, result.SkippedLinks);
    });

    [RelayCommand]
    private void Open(DiskTileViewModel? tile)
    {
        if (tile?.Node is { Children.Count: > 0 } node && Current is not null)
        {
            _parents.Push(Current);
            Show(node);
        }
    }

    private bool CanGoUp() => _parents.Count > 0;

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void Up()
    {
        if (_parents.TryPop(out var parent))
        {
            Show(parent);
        }
    }

    private readonly Stack<DiskNode> _parents = new();

    protected override void OnRunningChanged() => ScanCommand.NotifyCanExecuteChanged();

    partial void OnSelectedRootChanged(string? value) => ScanCommand.NotifyCanExecuteChanged();

    private void Show(DiskNode node)
    {
        Current = node;
        Location = Loc.Format("toolbox.disk-map.location", node.Path, Loc.Bytes(node.Size));
        Tiles.Clear();
        var items = node.Children.Select(static c => ((DiskNode?)c, c.Name, c.Size)).ToList();
        if (node.OwnFilesSize > 0)
        {
            items.Add((null, Loc.Get("toolbox.disk-map.files-here"), node.OwnFilesSize));
        }

        var index = 0;
        foreach (var tile in Treemap.Layout(items.Select(static i => ((i.Item1, i.Item2), i.Item3)).ToList(), new TreemapRect(0, 0, MapWidth, MapHeight)))
        {
            Tiles.Add(new DiskTileViewModel(tile.Item.Item1, tile.Item.Item2, tile.Size, tile.Bounds, index++));
        }

        UpCommand.NotifyCanExecuteChanged();
    }
}

public sealed class DiskTileViewModel(DiskNode? node, string name, long size, TreemapRect bounds, int index)
{
    public DiskNode? Node { get; } = node;

    public string Label { get; } = $"{name}\n{Loc.Bytes(size)}";

    public string ToolTip { get; } = $"{node?.Path ?? name} — {Loc.Bytes(size)}";

    public double X { get; } = bounds.X;

    public double Y { get; } = bounds.Y;

    public double Width { get; } = Math.Max(0, bounds.Width - 1);

    public double Height { get; } = Math.Max(0, bounds.Height - 1);

    /// <summary>Komşu kutular ayırt edilsin diye vurgu renginin değişen opaklığı.</summary>
    public double Shade { get; } = 0.35 + (0.12 * (index % 5));

    /// <summary>Küçük kutuda metin okunmaz; yalnızca ipucu gösterilir.</summary>
    public bool ShowsLabel { get; } = bounds.Width >= 60 && bounds.Height >= 32;
}

/// <summary>
/// Kopya dosya bulucu (ADR-0020 §5). Hiçbir kopya kendiliğinden seçilmez; her grupta en az biri kalır ve kaldırma
/// Geri Dönüşüm Kutusu'na yapılır.
/// </summary>
public sealed partial class DuplicatesViewModel(DuplicateFinder finder, DuplicateRemover remover, IDialogService dialogs)
    : ToolViewModel("toolbox.tab.duplicates")
{
    private const long Megabyte = 1024 * 1024;

    public ObservableCollection<string> Folders { get; } = [];

    public ObservableCollection<DuplicateGroupViewModel> Groups { get; } = [];

    public ObservableCollection<string> Results { get; } = [];

    public IReadOnlyList<int> MinimumSizes { get; } = [1, 10, 100];

    [ObservableProperty]
    public partial int MinimumSizeMb { get; set; } = 1;

    [RelayCommand]
    private void AddFolder()
    {
        if (dialogs.PickFolder() is { } folder && !Folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
        {
            Folders.Add(folder);
            ScanCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void ClearFolders()
    {
        Folders.Clear();
        ScanCommand.NotifyCanExecuteChanged();
    }

    private bool CanScan() => !IsRunning && Folders.Count > 0;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private Task ScanAsync() => RunToolAsync(async ct =>
    {
        var progress = new GuardedProgress<string>(path => Output = Loc.Format("toolbox.duplicates.scanning", path));
        var roots = Folders.ToList();
        var result = await Task.Run(() => finder.Find(roots, MinimumSizeMb * Megabyte, progress, ct), ct);
        progress.Complete();
        Groups.Clear();
        Results.Clear();
        foreach (var group in result.Groups)
        {
            Groups.Add(new DuplicateGroupViewModel(group));
        }

        Output = Loc.Format("toolbox.duplicates.done", result.Groups.Count, Loc.Bytes(result.Groups.Sum(static g => g.Reclaimable)), result.FilesScanned, result.Unreadable);
    });

    /// <summary>Her grupta ilk dosya dışındakileri seçer; kullanıcı yine tek tek değiştirebilir.</summary>
    [RelayCommand]
    private void SelectExtraCopies()
    {
        foreach (var group in Groups)
        {
            for (var i = 0; i < group.Files.Count; i++)
            {
                group.Files[i].IsSelected = i > 0;
            }
        }
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var file in Groups.SelectMany(static g => g.Files))
        {
            file.IsSelected = false;
        }
    }

    private bool CanRemove() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private Task RemoveAsync() => RunToolAsync(async ct =>
    {
        Results.Clear();
        var plan = Groups.Select(static g => (Group: g, Selected: g.Files.Where(static f => f.IsSelected).Select(static f => f.Path).ToList()))
            .Where(static p => p.Selected.Count > 0)
            .ToList();
        if (plan.Count == 0)
        {
            Output = Loc.Get("toolbox.duplicates.select-first");
            return;
        }

        foreach (var (group, _) in plan.Where(static p => p.Selected.Count == p.Group.Files.Count))
        {
            Results.Add(Loc.Format("toolbox.duplicates.keep-one", group.Header));
        }

        plan.RemoveAll(static p => p.Selected.Count == p.Group.Files.Count);
        var count = plan.Sum(static p => p.Selected.Count);
        if (count == 0 || !dialogs.Confirm(Loc.Format("toolbox.duplicates.confirm", count)))
        {
            return;
        }

        int recycled = 0, skipped = 0;
        foreach (var (group, selected) in plan)
        {
            ct.ThrowIfCancellationRequested();
            var results = await Task.Run(() => remover.Remove(group.Group, selected), ct);
            foreach (var result in results)
            {
                if (result.Outcome == RemoveOutcome.Recycled)
                {
                    recycled++;
                    group.Remove(result.Path);
                }
                else
                {
                    skipped++;
                    Results.Add(Loc.Format("toolbox.duplicates.line", result.Path, Loc.Get("toolbox.duplicates.outcome." + result.Outcome)));
                }
            }

            if (group.Files.Count < 2)
            {
                Groups.Remove(group);
            }
        }

        Output = Loc.Format("toolbox.duplicates.removed", recycled, skipped);
    });

    protected override void OnRunningChanged()
    {
        ScanCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
    }
}

public sealed class DuplicateGroupViewModel
{
    public DuplicateGroupViewModel(DuplicateGroup group)
    {
        Group = group;
        Header = Loc.Format("toolbox.duplicates.group", group.Paths.Count, Loc.Bytes(group.Size), Loc.Bytes(group.Reclaimable));
        Files = [.. group.Paths.Select(static p => new DuplicateFileViewModel(p))];
    }

    public DuplicateGroup Group { get; private set; }

    public string Header { get; }

    public ObservableCollection<DuplicateFileViewModel> Files { get; }

    /// <summary>Geri dönüşüm kutusuna giden dosya gruptan çıkar; sonraki kaldırma yalnızca kalanları bilir.</summary>
    public void Remove(string path)
    {
        if (Files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)) is { } file)
        {
            Files.Remove(file);
        }

        Group = Group with { Paths = [.. Group.Paths.Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase))] };
    }
}

public sealed partial class DuplicateFileViewModel(string path) : ObservableObject
{
    public string Path { get; } = path;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
