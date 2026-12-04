using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client;
using SsayCare.Client.Settings;
using SsayCare.Core.Safety;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>
/// Kontrol Paneli (Faz 1): yalnızca ölçülen durum. Açıklanabilir sağlık skoru, puanların kaynağı belgelenene
/// kadar (Faz 5, docs/SCORING.md) gösterilmez — uydurma bir sayı göstermek ürün ilkesine aykırı.
/// </summary>
public sealed partial class DashboardViewModel(IEngineGateway engine, QuickCleanService quickClean) : PageViewModel("nav.dashboard")
{
    public string ScoreNotice { get; } = Loc.Get("dashboard.score.later");

    public QuickCleanService QuickClean { get; } = quickClean;

    [ObservableProperty]
    public partial string EngineText { get; set; } = Loc.Get("dashboard.engine.disconnected");

    [ObservableProperty]
    public partial string? RestoreText { get; set; }

    [ObservableProperty]
    public partial bool RestoreNeedsAttention { get; set; }

    [ObservableProperty]
    public partial string? InterruptedText { get; set; }

    public override Task OnShownAsync() => RefreshAsync();

    [RelayCommand]
    private Task RefreshAsync() => RunAsync(async () =>
    {
        try
        {
            var status = await engine.SendAsync<EngineStatusResult>(new GetEngineStatusCommand(), null, CancellationToken.None);
            EngineText = Loc.Format("dashboard.engine.connected", status.EngineVersion);
            InterruptedText = status.InterruptedChangesets > 0 ? Loc.Format("dashboard.interrupted", status.InterruptedChangesets) : null;

            var restore = (await engine.SendAsync<RestorePointStatusResult>(new GetRestorePointStatusCommand(), null, CancellationToken.None)).Status;
            RestoreNeedsAttention = !restore.ProtectionEnabled;
            RestoreText = restore.ProtectionEnabled ? Loc.Format("dashboard.restore.on", Latest(restore)) : Loc.Get("dashboard.restore.off");
        }
        catch
        {
            EngineText = Loc.Get("dashboard.engine.disconnected");
            RestoreText = null;
            InterruptedText = null;
            throw;
        }
    });

    [RelayCommand]
    private Task QuickCleanAsync() => QuickClean.RunAsync();

    private static string Latest(RestorePointStatus status) => status switch
    {
        { LatestKnown: false } => Loc.Get("dashboard.restore.unknown"),
        { Latest: { } latest } => latest.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
        _ => Loc.Get("dashboard.restore.none"),
    };
}
