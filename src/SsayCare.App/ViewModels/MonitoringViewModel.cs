using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client.Monitoring;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>Periyodik UI zamanlayıcısı; testte elle tetiklenir.</summary>
public interface IUiTimer
{
    event EventHandler? Tick;

    bool IsRunning { get; }

    void BeginTicking();

    void EndTicking();
}

public sealed record ProcessRow(int Id, string Name, string Cpu, string Memory);

/// <summary>
/// Gerçek zamanlı izleme (CLAUDE.md §6.8, ADR-0021 §8). Örnekleme yalnızca sayfa görünürken çalışır (varsayılan 2 sn);
/// sayfa ya da pencere gizlenince durur. Süreç yalnızca kullanıcı isteyip onaylarsa kapatılır.
/// </summary>
public sealed partial class MonitoringViewModel : PageViewModel
{
    public const int ShownProcesses = 15;
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly Func<LiveSample> _system;
    private readonly Func<IReadOnlyList<ProcessSample>> _processes;
    private readonly IUiTimer _timer;
    private readonly IProcessCloser? _closer;
    private readonly IDialogService? _dialogs;
    private bool _sampling;
    private IReadOnlyList<ProcessSample> _lastProcesses = [];
    private readonly RollingSeries _cpuSeries = new();
    private readonly RollingSeries _memorySeries = new();
    private readonly RollingSeries _diskSeries = new();

    public MonitoringViewModel(Func<LiveSample> system, Func<IReadOnlyList<ProcessSample>> processes, IUiTimer timer, IProcessCloser? closer = null, IDialogService? dialogs = null)
        : base("monitoring.tab.live")
    {
        _system = system;
        _processes = processes;
        _timer = timer;
        _closer = closer;
        _dialogs = dialogs;
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    public ObservableCollection<ProcessRow> TopProcesses { get; } = [];

    [ObservableProperty]
    public partial double CpuPercent { get; set; }

    [ObservableProperty]
    public partial double MemoryPercent { get; set; }

    [ObservableProperty]
    public partial double DiskPercent { get; set; }

    /// <summary>Son iki dakikanın grafiği (<see cref="RollingSeries"/> tuvali); sayfa kapanınca sıfırlanmaz.</summary>
    [ObservableProperty]
    public partial PointCollection CpuHistory { get; set; } = [];

    [ObservableProperty]
    public partial PointCollection MemoryHistory { get; set; } = [];

    [ObservableProperty]
    public partial PointCollection DiskHistory { get; set; } = [];

    [ObservableProperty]
    public partial string? CpuText { get; set; }

    [ObservableProperty]
    public partial string? MemoryText { get; set; }

    [ObservableProperty]
    public partial string? DiskText { get; set; }

    [ObservableProperty]
    public partial string? NetworkText { get; set; }

    /// <summary>Doğruysa süreçler belleğe, değilse CPU'ya göre sıralanır.</summary>
    [ObservableProperty]
    public partial bool SortByMemory { get; set; }

    public override Task OnShownAsync()
    {
        _timer.BeginTicking();
        return RefreshAsync();
    }

    public override void OnHidden() => _timer.EndTicking();

    /// <summary>Önce pencereye kapanma isteği; penceresi yoksa veri kaybı uyarısıyla ikinci onay.</summary>
    [RelayCommand]
    private async Task CloseProcessAsync(ProcessRow row)
    {
        if (_closer is null || _dialogs is null || !_dialogs.Confirm(Loc.Format("monitoring.close.confirm", row.Name, row.Id)))
        {
            return;
        }

        var outcome = await Task.Run(() => _closer.Close(row.Id, row.Name, force: false));
        if (outcome == CloseOutcome.NoWindow)
        {
            if (!_dialogs.Confirm(Loc.Format("monitoring.close.force", row.Name, row.Id)))
            {
                return;
            }

            outcome = await Task.Run(() => _closer.Close(row.Id, row.Name, force: true));
        }

        StatusText = Loc.Format("monitoring.close." + outcome, row.Name);
    }

    /// <summary>Sıralama yeni örnek beklemeden son örneğe uygulanır.</summary>
    partial void OnSortByMemoryChanged(bool value) => ShowProcesses();

    /// <summary>Örnekler iş parçacığı havuzunda alınır; önceki örnek bitmeden yenisi başlamaz.</summary>
    internal async Task RefreshAsync()
    {
        if (_sampling)
        {
            return;
        }

        _sampling = true;
        try
        {
            var (live, processes) = await Task.Run(() => (_system(), _processes()));
            Show(live, processes);
            ErrorText = null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorText = Client.ErrorText.For(ex);
        }
        finally
        {
            _sampling = false;
        }
    }

    private void Show(LiveSample live, IReadOnlyList<ProcessSample> processes)
    {
        CpuPercent = live.CpuPercent;
        MemoryPercent = live.MemoryPercent;
        DiskPercent = live.DiskBusyPercent ?? 0;
        _cpuSeries.Add(live.CpuPercent);
        _memorySeries.Add(live.MemoryPercent);
        CpuHistory = _cpuSeries.ToPoints();
        MemoryHistory = _memorySeries.ToPoints();
        if (live.DiskBusyPercent is { } busy)
        {
            _diskSeries.Add(busy);
            DiskHistory = _diskSeries.ToPoints();
        }

        CpuText = Percent(live.CpuPercent);
        MemoryText = Loc.Format("monitoring.live.memory.value", Loc.Bytes(live.MemoryUsedBytes), Loc.Bytes(live.MemoryTotalBytes), Percent(live.MemoryPercent));
        DiskText = live.DiskBusyPercent is { } disk ? Percent(disk) : Loc.Get("monitoring.live.measuring");
        NetworkText = live.NetworkBytesPerSecond is { } rate ? Loc.Format("monitoring.live.network.value", Loc.Bytes(rate)) : Loc.Get("monitoring.live.measuring");

        _lastProcesses = processes;
        ShowProcesses();
    }

    private void ShowProcesses()
    {
        var top = (SortByMemory
                ? _lastProcesses.OrderByDescending(static p => p.PrivateBytes ?? -1)
                : _lastProcesses.OrderByDescending(static p => p.CpuPercent ?? -1).ThenByDescending(static p => p.PrivateBytes ?? -1))
            .Where(static p => p.Id is not 0)
            .Take(ShownProcesses);
        TopProcesses.Clear();
        foreach (var p in top)
        {
            TopProcesses.Add(new ProcessRow(
                p.Id,
                p.Name,
                p.CpuPercent is { } cpu ? Percent(cpu) : "–",
                p.PrivateBytes is { } bytes ? Loc.Bytes(bytes) : "–"));
        }
    }

    private static string Percent(double value) => (value / 100).ToString("P0", CultureInfo.CurrentCulture);
}
