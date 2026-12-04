using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.Shredding;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>Gizlilik araçları için dış dünya: dosya/boş alan silme, ortam türü, pano. Testte sahte verilir.</summary>
public sealed record PrivacyTools(
    FileShredder Shredder,
    FreeSpaceWiper Wiper,
    IStorageMediaDetector Media,
    Func<IReadOnlyList<string>> FixedDrives,
    Func<ClipboardCleanResult> ClearClipboard);

/// <summary>
/// Dosya parçalayıcı, boş alan silme ve pano temizliği (CLAUDE.md §6.5). Kullanıcı yetkisiyle bu süreçte çalışır.
/// Parçalama geri alınamaz: Geçmiş'te görünmez, her çalıştırma açık onay ister ve SSD sınırı dürüstçe söylenir.
/// </summary>
public sealed partial class PrivacyToolsViewModel(PrivacyTools tools, IDialogService dialogs) : PageViewModel("privacy.tools.title")
{
    private CancellationTokenSource? _cancel;

    public ObservableCollection<string> Files { get; } = [];

    public ObservableCollection<string> Results { get; } = [];

    public ObservableCollection<WipeDriveViewModel> Drives { get; } = [];

    public IReadOnlyList<ShredMethodOption> Methods { get; } =
        [new(ShredMethod.OnePass, Loc.Get("privacy.shred.method.OnePass")), new(ShredMethod.ThreePass, Loc.Get("privacy.shred.method.ThreePass"))];

    [ObservableProperty]
    public partial ShredMethodOption? SelectedMethod { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(WipeCommand))]
    public partial WipeDriveViewModel? SelectedDrive { get; set; }

    [ObservableProperty]
    public partial string? Output { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; set; }

    public override Task OnShownAsync()
    {
        SelectedMethod ??= Methods[0];
        if (Drives.Count == 0)
        {
            foreach (var root in tools.FixedDrives())
            {
                var refusal = tools.Wiper.Check(root, out var media);
                Drives.Add(new WipeDriveViewModel(root, media, refusal));
            }

            SelectedDrive = Drives.FirstOrDefault(static d => d.CanWipe);
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private void AddFiles()
    {
        foreach (var file in dialogs.PickFiles().Where(f => !Files.Contains(f, StringComparer.OrdinalIgnoreCase)))
        {
            Files.Add(file);
        }

        ShredCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ClearFiles()
    {
        Files.Clear();
        ShredCommand.NotifyCanExecuteChanged();
    }

    private bool CanShred() => Files.Count > 0 && !IsRunning;

    [RelayCommand(CanExecute = nameof(CanShred))]
    private Task ShredAsync() => RunToolAsync(async ct =>
    {
        var ssd = Files.Select(static f => Path.GetPathRoot(f) ?? string.Empty).Distinct(StringComparer.OrdinalIgnoreCase)
            .Any(root => tools.Media.Detect(root) != StorageMedia.Hdd);
        var message = Loc.Format("privacy.shred.confirm", Files.Count) + (ssd ? "\n\n" + Loc.Get("privacy.shred.ssd-warning") : string.Empty);
        if (!dialogs.Confirm(message))
        {
            return;
        }

        var method = (SelectedMethod ?? Methods[0]).Method;
        // Progress<T> bağlam yoksa iş parçacığı havuzuna dağıtır; geciken bir ilerleme iletisi son sonucu ezmemeli.
        var gate = new Lock();
        var finished = false;
        var progress = new Progress<ShredProgress>(p =>
        {
            lock (gate)
            {
                if (!finished)
                {
                    Output = Loc.Format("privacy.shred.progress", p.FileIndex + 1, p.FileCount, p.Pass, p.PassCount, Path.GetFileName(p.Path));
                }
            }
        });
        var results = await tools.Shredder.ShredAsync([.. Files], method, progress, ct);
        lock (gate)
        {
            finished = true;
        }

        Results.Clear();
        foreach (var result in results.Where(static r => r.Outcome != ShredOutcome.Shredded))
        {
            Results.Add(result.Outcome switch
            {
                ShredOutcome.Refused => Loc.Format("privacy.shred.line", result.Path, Loc.Get("privacy.shred.refused." + result.Refusal)),
                ShredOutcome.Failed => Loc.Format("privacy.shred.line", result.Path, result.Error ?? string.Empty),
                _ => Loc.Format("privacy.shred.line", result.Path, Loc.Get("outcome.Cancelled")),
            });
        }

        var shredded = results.Where(static r => r.Outcome == ShredOutcome.Shredded).Select(static r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in shredded)
        {
            Files.Remove(path);
        }

        Output = Loc.Format("privacy.shred.result", shredded.Count, results.Count(static r => r.Outcome == ShredOutcome.Refused), results.Count(static r => r.Outcome is ShredOutcome.Failed or ShredOutcome.Cancelled));
    });

    private bool CanWipe() => SelectedDrive is { CanWipe: true } && !IsRunning;

    [RelayCommand(CanExecute = nameof(CanWipe))]
    private Task WipeAsync() => RunToolAsync(async ct =>
    {
        var drive = SelectedDrive!;
        var message = Loc.Format("privacy.wipe.confirm", drive.Root)
            + (drive.Media == StorageMedia.Unknown ? "\n\n" + Loc.Get("privacy.wipe.unknown-media") : string.Empty);
        if (!dialogs.Confirm(message))
        {
            return;
        }

        var gate = new Lock();
        var finished = false;
        var progress = new Progress<string>(line =>
        {
            lock (gate)
            {
                if (!finished)
                {
                    Output = line;
                }
            }
        });
        var result = await tools.Wiper.WipeAsync(drive.Root, progress, ct);
        lock (gate)
        {
            finished = true;
        }

        Output = result.Outcome switch
        {
            WipeOutcome.Completed => Loc.Format("privacy.wipe.done", drive.Root),
            WipeOutcome.Cancelled => Loc.Get("outcome.Cancelled"),
            _ => Loc.Format("privacy.wipe.failed", result.ExitCode),
        };
    });

    [RelayCommand]
    private void ClearClipboard()
    {
        var result = tools.ClearClipboard();
        Output = Loc.Get(result switch
        {
            { ContentCleared: true, HistoryCleared: true } => "privacy.clipboard.done-history",
            { ContentCleared: true } => "privacy.clipboard.done",
            _ => "privacy.clipboard.failed",
        });
    }

    private bool CanCancel() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _cancel?.Cancel();

    private Task RunToolAsync(Func<CancellationToken, Task> work) => RunAsync(async () =>
    {
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        IsRunning = true;
        NotifyRunCommands();
        try
        {
            await work(cancel.Token);
        }
        finally
        {
            IsRunning = false;
            _cancel = null;
            NotifyRunCommands();
        }
    });

    private void NotifyRunCommands()
    {
        ShredCommand.NotifyCanExecuteChanged();
        WipeCommand.NotifyCanExecuteChanged();
    }
}

public sealed record ShredMethodOption(ShredMethod Method, string Title);

public sealed class WipeDriveViewModel(string root, StorageMedia media, WipeRefusal? refusal)
{
    public string Root { get; } = root;

    public StorageMedia Media { get; } = media;

    public bool CanWipe { get; } = refusal is null;

    public string Title { get; } = refusal is { } r
        ? Loc.Format("privacy.wipe.drive", root, Loc.Get("privacy.wipe.refused." + r))
        : Loc.Format("privacy.wipe.drive", root, Loc.Get("privacy.wipe.media." + media));
}
