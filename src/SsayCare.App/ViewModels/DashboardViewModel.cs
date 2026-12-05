using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SsayCare.App.Services;
using SsayCare.Client;
using SsayCare.Core.Health;
using SsayCare.Core.Ports;
using SsayCare.Core.Reports;
using SsayCare.Core.Safety;
using SsayCare.Ipc.Protocol;
using SsayCare.Localization;

namespace SsayCare.App.ViewModels;

/// <summary>Bir ölçümün önce/sonra satırı. Ölçülemeyen değer "—" olarak gösterilir.</summary>
public sealed record MetricRow(string Label, string Then, string Now);

/// <summary>
/// Kontrol Paneli: açıklanabilir sağlık skoru (docs/SCORING.md), önce/sonra ölçümleri ve trend. Skor yalnızca kullanıcı
/// "PC Kontrolü"nü başlattığında hesaplanır; sayfa açılırken yalnızca kayıtlı geçmiş okunur (ucuz, analiz çalıştırmaz).
/// </summary>
public sealed partial class DashboardViewModel(IEngineGateway engine, QuickCleanService quickClean) : PageViewModel("nav.dashboard")
{
    public const double TrendWidth = 360;
    public const double TrendHeight = 80;
    private const string Missing = "—";

    /// <summary>
    /// Bu oturumdaki son PC Kontrolü (kesinti listesiyle). Sayfaya her dönüşte kayıtlı geçmişteki eski skor yerine bu
    /// gösterilir; ilk açılış sihirbazının yaptığı kontrol de buradan gelir.
    /// </summary>
    private HealthResult? _lastCheck;

    public QuickCleanService QuickClean { get; } = quickClean;

    public ObservableCollection<string> Deductions { get; } = [];

    public ObservableCollection<string> Unknown { get; } = [];

    public ObservableCollection<MetricRow> Metrics { get; } = [];

    [ObservableProperty]
    public partial string EngineText { get; set; } = Loc.Get("dashboard.engine.disconnected");

    [ObservableProperty]
    public partial string? RestoreText { get; set; }

    [ObservableProperty]
    public partial bool RestoreNeedsAttention { get; set; }

    [ObservableProperty]
    public partial string? InterruptedText { get; set; }

    [ObservableProperty]
    public partial string ScoreText { get; set; } = Missing;

    [ObservableProperty]
    public partial ReportStatus ScoreStatus { get; set; } = ReportStatus.Unknown;

    [ObservableProperty]
    public partial string ScoreCaption { get; set; } = Loc.Get("dashboard.health.never");

    /// <summary>Skor halkasının doluluğu (0-100); henüz skor yoksa 0.</summary>
    [ObservableProperty]
    public partial double ScoreValue { get; set; }

    [ObservableProperty]
    public partial int TrendDays { get; set; } = 30;

    [ObservableProperty]
    public partial PointCollection TrendPoints { get; set; } = [];

    [ObservableProperty]
    public partial string? TrendCaption { get; set; }

    [ObservableProperty]
    public partial bool HasMetrics { get; set; }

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

            await LoadHistoryAsync(_lastCheck?.Current);
        }
        catch
        {
            EngineText = Loc.Get("dashboard.engine.disconnected");
            RestoreText = null;
            InterruptedText = null;
            throw;
        }
    });

    /// <summary>PC Kontrolü: raporları üretir ve hızlı temizliğe uygun eylemleri yalnızca analiz eder; hiçbir şey uygulamaz.</summary>
    [RelayCommand]
    private Task CheckAsync() => RunAsync(async () =>
    {
        var result = await engine.SendAsync<HealthResult>(new GetHealthCommand(), null, CancellationToken.None);
        ShowCheck(result);
        await LoadHistoryAsync(result.Current);
    }, "dashboard.health.checking");

    [RelayCommand]
    private Task ShowRangeAsync(string days) => RunAsync(async () =>
    {
        TrendDays = int.Parse(days, CultureInfo.InvariantCulture);
        await LoadHistoryAsync(null);
    });

    [RelayCommand]
    private Task QuickCleanAsync() => QuickClean.RunAsync();

    /// <summary>Az önce yapılmış bir PC Kontrolünü gösterir (sayfa içinden ya da ilk açılış sihirbazından).</summary>
    public void ShowCheck(HealthResult result)
    {
        _lastCheck = result;
        ShowScore(result.Score);
    }

    internal void ShowScore(HealthScore score)
    {
        ScoreText = score.Value.ToString(CultureInfo.CurrentCulture);
        ScoreValue = score.Value;
        ScoreStatus = StatusFor(score.Value);
        ScoreCaption = Loc.Format("dashboard.health.checked", score.At.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
        Deductions.Clear();
        foreach (var d in score.Deductions)
        {
            Deductions.Add(Loc.Format("dashboard.health.deduction", d.Points, Loc.Text(d.Title), d.Source));
        }

        if (score.Deductions.Count == 0)
        {
            Deductions.Add(Loc.Get("dashboard.health.no-deductions"));
        }

        Unknown.Clear();
        foreach (var u in score.Unknown)
        {
            Unknown.Add(Loc.Format("dashboard.health.unknown", Loc.Text(u)));
        }
    }

    internal static ReportStatus StatusFor(int score) => score switch
    {
        >= 80 => ReportStatus.Good,
        >= 50 => ReportStatus.Warning,
        _ => ReportStatus.Bad,
    };

    private async Task LoadHistoryAsync(MetricSample? current)
    {
        var samples = (await engine.SendAsync<MetricsHistoryResult>(new GetMetricsHistoryCommand(TrendDays), null, CancellationToken.None)).Samples;
        var latest = current ?? (samples.Count > 0 ? samples[^1] : null);
        if (current is null && latest?.HealthScore is { } stored)
        {
            // Kayıtlı skorun kesinti listesi saklanmaz: yeniden görmek için PC Kontrolü gerekir.
            ScoreText = stored.ToString(CultureInfo.CurrentCulture);
            ScoreValue = stored;
            ScoreStatus = StatusFor(stored);
            ScoreCaption = Loc.Format("dashboard.health.stored", latest.At.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
        }

        ShowMetrics(samples.Count > 0 ? samples[0] : null, latest);
        ShowTrend(samples);
    }

    private void ShowMetrics(MetricSample? then, MetricSample? now)
    {
        Metrics.Clear();
        HasMetrics = now is not null;
        if (now is null)
        {
            return;
        }

        Metrics.Add(Row("dashboard.metric.free", then?.SystemDriveFreeBytes, now.SystemDriveFreeBytes, static v => Loc.Bytes(v)));
        Metrics.Add(Row("dashboard.metric.startup", then?.StartupItems, now.StartupItems, Number));
        Metrics.Add(Row("dashboard.metric.boot", then?.LastBootMs, now.LastBootMs, static v => Loc.Format("dashboard.metric.seconds", (v / 1000.0).ToString("0.0", CultureInfo.CurrentCulture))));
        Metrics.Add(Row("dashboard.metric.processes", then?.ProcessCount, now.ProcessCount, Number));
        Metrics.Add(Row("dashboard.metric.committed", then?.CommittedBytes, now.CommittedBytes, static v => Loc.Bytes(v)));
    }

    private void ShowTrend(IReadOnlyList<MetricSample> samples)
    {
        var scored = samples.Where(static s => s.HealthScore is not null).ToList();
        var points = new PointCollection();
        if (scored.Count >= 2)
        {
            var start = scored[0].At;
            var span = Math.Max(1, (scored[^1].At - start).TotalSeconds);
            foreach (var s in scored)
            {
                points.Add(new Point((s.At - start).TotalSeconds / span * TrendWidth, TrendHeight - (s.HealthScore!.Value / 100.0 * TrendHeight)));
            }
        }

        points.Freeze();
        TrendPoints = points;
        TrendCaption = scored.Count >= 2 ? Loc.Format("dashboard.trend.caption", scored.Count, TrendDays) : Loc.Get("dashboard.trend.empty");
    }

    private static MetricRow Row<T>(string key, T? then, T? now, Func<T, string> format)
        where T : struct =>
        new(Loc.Get(key), then is { } t ? format(t) : Missing, now is { } n ? format(n) : Missing);

    private static string Number<T>(T value)
        where T : IFormattable => value.ToString(null, CultureInfo.CurrentCulture);

    private static string Latest(RestorePointStatus status) => status switch
    {
        { LatestKnown: false } => Loc.Get("dashboard.restore.unknown"),
        { Latest: { } latest } => latest.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
        _ => Loc.Get("dashboard.restore.none"),
    };
}
