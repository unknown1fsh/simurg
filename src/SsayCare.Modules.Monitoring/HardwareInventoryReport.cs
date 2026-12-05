using System.Globalization;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;

namespace SsayCare.Modules.Monitoring;

/// <summary>
/// Donanım envanteri (CLAUDE.md §6.8). Salt okumadır. Okunamayan bölüm <see cref="ReportStatus.Unknown"/> olur; değer
/// tahmin edilmez. Yalnızca pil yıpranması bir uyarı üretir, gerisi bilgidir.
/// </summary>
internal sealed class HardwareInventoryReport : IReportProvider
{
    /// <summary>VARSAYIM: Tam şarj kapasitesi tasarımın %60'ının altına inen pil belirgin biçimde yıpranmıştır (üreticiler değiştirme eşiğini genelde %60-80 arasında verir).</summary>
    internal const int WornBatteryPercent = 60;

    private const string Missing = "–";

    public ReportDescriptor Descriptor { get; } = new(
        new ActionId(MonitoringModule.Inventory),
        ActionCategory.Monitoring,
        new LocalizedText(MonitoringText.Title(MonitoringModule.Inventory)),
        new LocalizedText(MonitoringText.Description(MonitoringModule.Inventory)),
        ActionScope.Machine);

    public Task<Report> GenerateAsync(ReportEnvironment environment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var inventory = environment.Probes.RequiredHardware.Read();
        ct.ThrowIfCancellationRequested();
        var sections = new List<ReportSection>
        {
            Section("processor", Processors(inventory.Processors)),
            Section("gpu", Gpus(inventory.Gpus)),
            Section("memory", Memory(inventory.Memory)),
            Section("board", Board(inventory.Board)),
            Section("disk", Disks(inventory.Disks)),
            Section("battery", Batteries(inventory.Batteries)),
        };
        return Task.FromResult(new Report(Descriptor.Id, environment.Context.Clock.UtcNow, sections));
    }

    internal static IReadOnlyList<ReportItem> Processors(IReadOnlyList<ProcessorInfo>? processors) =>
        processors is null
            ? [Unreadable("processor")]
            : [.. processors.Select(static (p, i) => Item($"processor.{i}", "processor", ReportStatus.Info, "processor", p.Name, Number(p.Cores), Number(p.LogicalProcessors), Number(p.MaxClockMhz)))];

    internal static IReadOnlyList<ReportItem> Gpus(IReadOnlyList<GpuInfo>? gpus) =>
        gpus is null
            ? [Unreadable("gpu")]
            : [.. gpus.Select(static (g, i) => Item($"gpu.{i}", "gpu", ReportStatus.Info, "gpu", g.Name, g.DriverVersion ?? Missing, Date(g.DriverDate)))];

    internal static IReadOnlyList<ReportItem> Memory(IReadOnlyList<MemoryModuleInfo>? modules)
    {
        if (modules is null)
        {
            return [Unreadable("memory")];
        }

        var items = new List<ReportItem>
        {
            Item("memory.total", "memory.total", ReportStatus.Info, "memory.total", LocalizedText.BytesArg(modules.Sum(static m => m.CapacityBytes)), Number(modules.Count)),
        };
        items.AddRange(modules.Select(static (m, i) => Item(
            $"memory.{i}",
            "memory.module",
            ReportStatus.Info,
            "memory.module",
            m.Slot ?? Missing,
            LocalizedText.BytesArg(m.CapacityBytes),
            Number(m.SpeedMts),
            Join(m.Manufacturer, m.PartNumber))));
        return items;
    }

    internal static IReadOnlyList<ReportItem> Board(BoardInfo? board) =>
        board is null
            ? [Unreadable("board")]
            :
            [
                Item("board", "board", ReportStatus.Info, "board", Join(board.Manufacturer, board.Product)),
                Item("bios", "bios", ReportStatus.Info, "bios", Join(board.BiosVendor, board.BiosVersion), Date(board.BiosDate)),
            ];

    internal static IReadOnlyList<ReportItem> Disks(IReadOnlyList<PhysicalDiskInfo>? disks) =>
        disks is null
            ? [Unreadable("disk")]
            : [.. disks.Select(static (d, i) => Item(
                $"disk.{i}",
                "disk",
                ReportStatus.Info,
                "disk." + d.Media.ToString().ToLowerInvariant(),
                d.Name,
                LocalizedText.BytesArg(d.SizeBytes),
                d.Bus ?? Missing))];

    internal static IReadOnlyList<ReportItem> Batteries(IReadOnlyList<BatteryInfo>? batteries)
    {
        if (batteries is null)
        {
            return [Unreadable("battery")];
        }

        if (batteries.Count == 0)
        {
            return [Item("battery", "battery", ReportStatus.Info, "battery.none")];
        }

        return [.. batteries.Select(static (b, i) => Battery($"battery.{i}", b))];
    }

    private static ReportItem Battery(string key, BatteryInfo battery)
    {
        if (battery is not { DesignCapacityMwh: > 0 and var design, FullChargeCapacityMwh: > 0 and var full })
        {
            return Item(key, "battery", ReportStatus.Unknown, "battery.unknown", battery.Name ?? Missing);
        }

        var percent = (int)Math.Round(100.0 * full / design);
        return percent < WornBatteryPercent
            ? new ReportItem(
                key,
                new LocalizedText(MonitoringText.ItemTitle("battery")),
                ReportStatus.Warning,
                Detail("battery.worn", battery.Name ?? Missing, Number(percent), Whole(full), Whole(design)),
                new LocalizedText(MonitoringText.Remedy("battery")))
            : Item(key, "battery", ReportStatus.Good, "battery.health", battery.Name ?? Missing, Number(percent), Whole(full), Whole(design));
    }

    private static ReportItem Unreadable(string key) => Item(key, key, ReportStatus.Unknown, "unreadable");

    private static ReportSection Section(string key, IReadOnlyList<ReportItem> items) =>
        new(key, new LocalizedText(MonitoringText.Section(key)), items);

    private static ReportItem Item(string key, string title, ReportStatus status, string detail, params string[] args) =>
        new(key, new LocalizedText(MonitoringText.ItemTitle(title)), status, Detail(detail, args));

    private static LocalizedText Detail(string detail, params string[] args) => new(MonitoringText.Detail(detail), args);

    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? Missing;

    private static string Whole(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateTimeOffset? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? Missing;

    private static string Join(string? first, string? second) =>
        string.Join(' ', new[] { first, second }.Where(static s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } text ? text : Missing;
}
