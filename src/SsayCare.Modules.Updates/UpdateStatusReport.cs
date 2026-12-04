using System.Globalization;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;

namespace SsayCare.Modules.Updates;

/// <summary>
/// Windows Update durumu (ADR-0020 §3c). Salt okumadır ve ağa çıkmaz: bekleyen güncellemeler WUA'nın son taramasından
/// okunur. Ekran kartı sürücüsü yalnızca gösterilir; güncel sürüm üreticinin resmi sitesinden denetlenir.
/// </summary>
internal sealed class UpdateStatusReport : IReportProvider
{
    /// <summary>Bu süreden eski başarısız kurulumlar artık sorun sayılmaz (sonradan başarıyla kurulmuş olabilir).</summary>
    internal static readonly TimeSpan FailureWindow = TimeSpan.FromDays(30);

    internal const int HistoryDepth = 50;
    internal const int MaxListedUpdates = 20;
    private const string WindowsUpdatePage = "ms-settings:windowsupdate";

    public ReportDescriptor Descriptor { get; } = new(
        new ActionId(UpdatesModule.Status),
        ActionCategory.Updates,
        new LocalizedText(UpdatesText.Title(UpdatesModule.Status)),
        new LocalizedText(UpdatesText.Description(UpdatesModule.Status)),
        ActionScope.Machine);

    public Task<Report> GenerateAsync(ReportEnvironment environment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var probe = environment.Probes.RequiredUpdates;
        var now = environment.Context.Clock.UtcNow;
        var pending = probe.GetPendingUpdates();
        var sections = new List<ReportSection>
        {
            Section("windows-update", [Pending(pending), Reboot(probe.IsRebootPending()), Failures(probe.GetRecentHistory(HistoryDepth), now)]),
        };
        if (pending is { Count: > 0 })
        {
            sections.Add(Section("pending", [.. pending.Take(MaxListedUpdates).Select(static u => Item("pending.update", ReportStatus.Info, "title", [u.Title]))]));
        }

        ct.ThrowIfCancellationRequested();
        sections.Add(Section("drivers", VideoDrivers(probe.GetVideoDrivers())));
        return Task.FromResult(new Report(Descriptor.Id, now, sections));
    }

    internal static ReportItem Pending(IReadOnlyList<AvailableUpdate>? pending) => pending switch
    {
        null => Item("pending", ReportStatus.Unknown, "unknown"),
        { Count: 0 } => Item("pending", ReportStatus.Good, "none"),
        _ => Item("pending", ReportStatus.Warning, "count", [Count(pending.Count)], "pending", WindowsUpdatePage),
    };

    internal static ReportItem Reboot(bool? rebootPending) => rebootPending switch
    {
        true => Item("reboot", ReportStatus.Warning, "pending", remedy: "reboot", uri: WindowsUpdatePage),
        false => Item("reboot", ReportStatus.Good, "none"),
        null => Item("reboot", ReportStatus.Unknown, "unknown"),
    };

    /// <summary>
    /// Pencere içindeki başarısız kayıtlardan, aynı başlık daha sonra başarıyla kurulmamış olanlar sayılır.
    /// </summary>
    internal static ReportItem Failures(IReadOnlyList<UpdateHistoryEntry>? history, DateTimeOffset now)
    {
        if (history is null)
        {
            return Item("failures", ReportStatus.Unknown, "unknown");
        }

        var recent = history.Where(e => now - e.Date <= FailureWindow).ToList();
        var failed = recent
            .Where(static e => e.Result is UpdateOperationResult.Failed or UpdateOperationResult.Aborted)
            .Where(f => !recent.Any(s => s.Title == f.Title && s.Date > f.Date && s.Result is UpdateOperationResult.Succeeded or UpdateOperationResult.SucceededWithErrors))
            .GroupBy(static e => e.Title, StringComparer.Ordinal)
            .Select(static g => g.MaxBy(static e => e.Date)!)
            .OrderByDescending(static e => e.Date)
            .ToList();
        if (failed.Count == 0)
        {
            return Item("failures", ReportStatus.Good, "none");
        }

        var newest = failed[0];
        return Item(
            "failures",
            ReportStatus.Warning,
            "count",
            [Count(failed.Count), newest.Title, "0x" + newest.HResult.ToString("X8", CultureInfo.InvariantCulture)],
            "failures",
            WindowsUpdatePage);
    }

    internal static IReadOnlyList<ReportItem> VideoDrivers(IReadOnlyList<VideoDriver>? drivers)
    {
        if (drivers is null)
        {
            return [Item("gpu", ReportStatus.Unknown, "unknown")];
        }

        return [.. drivers.Select(static d => Item(
            "gpu",
            ReportStatus.Info,
            d.Date is null ? "version-undated" : "version",
            d.Date is { } date
                ? [d.Name, d.Version ?? "-", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)]
                : [d.Name, d.Version ?? "-"],
            "gpu"))];
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static ReportSection Section(string key, IReadOnlyList<ReportItem> items) =>
        new(key, new LocalizedText(UpdatesText.Section(key)), items);

    private static ReportItem Item(string key, ReportStatus status, string detail, IReadOnlyList<string>? args = null, string? remedy = null, string? uri = null) =>
        new(
            key,
            new LocalizedText(UpdatesText.ItemTitle(key)),
            status,
            new LocalizedText(UpdatesText.Detail(key, detail), args ?? []),
            remedy is null ? null : new LocalizedText(UpdatesText.Remedy(remedy)),
            uri);
}
