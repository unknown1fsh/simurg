using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Halka rengi bir skor değil, ölçülen durumdur (skor Faz 5'te, açıklanabilir olarak): Engine yoksa gri,
/// Sistem Koruması kapalı ya da yarıda kalmış işlem varsa sarı, aksi hâlde yeşil.
/// </summary>
public enum HealthRing
{
    Unknown,
    Good,
    Attention,
}

/// <summary>Yüzen butonun durumu ve hızlı eylemleri. Pencere davranışı (Win32) görünüm tarafında.</summary>
public sealed partial class FloatingButtonViewModel : ObservableObject
{
    private readonly IEngineGateway _engine;
    private readonly SystemSnapshot _snapshot;

    public FloatingButtonViewModel(IEngineGateway engine, QuickCleanService quickClean, SystemSnapshot snapshot, Action openMain, Action openSettings, Action hideForSession, Action resetPosition)
    {
        _engine = engine;
        _snapshot = snapshot;
        QuickClean = quickClean;
        OpenMainCommand = new RelayCommand(openMain);
        OpenSettingsCommand = new RelayCommand(openSettings);
        HideCommand = new RelayCommand(hideForSession);
        ResetPositionCommand = new RelayCommand(resetPosition);
        QuickCleanCommand = new AsyncRelayCommand(RunQuickCleanAsync, () => !QuickClean.IsRunning);
        QuickClean.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(QuickCleanService.IsRunning))
            {
                OnPropertyChanged(nameof(IsWorking));
                QuickCleanCommand.NotifyCanExecuteChanged();
            }
        };
    }

    public string AccessibleName { get; } = Loc.Get("fab.name");

    public QuickCleanService QuickClean { get; }

    public bool IsWorking => QuickClean.IsRunning;

    public IRelayCommand OpenMainCommand { get; }

    public IRelayCommand OpenSettingsCommand { get; }

    public IRelayCommand HideCommand { get; }

    public IRelayCommand ResetPositionCommand { get; }

    public IAsyncRelayCommand QuickCleanCommand { get; }

    [ObservableProperty]
    public partial HealthRing Ring { get; set; }

    [ObservableProperty]
    public partial string? CpuText { get; set; }

    [ObservableProperty]
    public partial string? MemoryText { get; set; }

    [ObservableProperty]
    public partial string? DiskText { get; set; }

    /// <summary>Halka durumunu Engine'den tazeler. Hata yutulmaz ama butonu düşürmez: durum "bilinmiyor" olur.</summary>
    public async Task RefreshRingAsync()
    {
        try
        {
            var status = await _engine.SendAsync<EngineStatusResult>(new GetEngineStatusCommand(), null, CancellationToken.None);
            var restore = (await _engine.SendAsync<RestorePointStatusResult>(new GetRestorePointStatusCommand(), null, CancellationToken.None)).Status;
            Ring = status.InterruptedChangesets > 0 || !restore.ProtectionEnabled ? HealthRing.Attention : HealthRing.Good;
        }
        catch (Exception ex) when (ex is Ipc.Client.EngineCommandException or System.IO.IOException or OperationCanceledException)
        {
            Ring = HealthRing.Unknown;
        }
    }

    /// <summary>Mini durum kartı; yalnızca kart açıkken çağrılır.</summary>
    public void SampleStatus()
    {
        var sample = _snapshot.Sample();
        CpuText = $"{Loc.Get("fab.cpu")}  {sample.CpuPercent:N0}%";
        MemoryText = $"{Loc.Get("fab.ram")}  {sample.MemoryPercent:N0}%";
        DiskText = sample.SystemDriveFreeBytes < 0 ? null : $"{Loc.Get("fab.disk")}  {Loc.Bytes(sample.SystemDriveFreeBytes)}";
    }

    private async Task RunQuickCleanAsync()
    {
        await QuickClean.RunAsync();
        await RefreshRingAsync();
    }
}
