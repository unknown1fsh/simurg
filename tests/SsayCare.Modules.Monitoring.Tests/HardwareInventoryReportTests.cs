using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;
using SsayCare.Testing;

namespace SsayCare.Modules.Monitoring.Tests;

public sealed class HardwareInventoryReportTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Unreadable_sections_are_unknown_and_nothing_is_guessed()
    {
        var report = await GenerateAsync(new HardwareInventory(null, null, null, null, null, null));

        report.Sections.Select(static s => s.Key).Should().Equal("processor", "gpu", "memory", "board", "disk", "battery");
        report.Sections.Should().AllSatisfy(static s => s.Items.Should().ContainSingle()
            .Which.Should().Match<ReportItem>(static i => i.Status == ReportStatus.Unknown && i.Detail!.Key == "monitoring.detail.unreadable"));
    }

    [Fact]
    public async Task A_full_inventory_is_informational_with_sizes_as_byte_arguments()
    {
        var inventory = new HardwareInventory(
            [new ProcessorInfo("CPU X", 8, 16, 4200)],
            [new GpuInfo("GPU Y", "31.0.1", Now.AddMonths(-2))],
            [new MemoryModuleInfo(16L << 30, 5600, "Maker", "PN-1", "DIMM A1"), new MemoryModuleInfo(16L << 30, null, null, null, null)],
            new BoardInfo("Board Co", "B650", "AMI", "1.2", null),
            [new PhysicalDiskInfo("NVMe 1", 1L << 40, DiskMedia.Ssd, "NVMe"), new PhysicalDiskInfo("Old", 500L << 30, DiskMedia.Hdd, null)],
            []);

        var report = await GenerateAsync(inventory);

        report.Status.Should().Be(ReportStatus.Info);
        Item(report, "memory", "memory.total").Detail!.Args.Should().Equal(LocalizedText.BytesArg(32L << 30), "2");
        Item(report, "memory", "memory.1").Detail!.Args.Should().Equal("–", LocalizedText.BytesArg(16L << 30), "–", "–");
        Item(report, "disk", "disk.0").Detail!.Key.Should().Be("monitoring.detail.disk.ssd");
        Item(report, "disk", "disk.1").Detail!.Key.Should().Be("monitoring.detail.disk.hdd");
        Item(report, "board", "bios").Detail!.Args.Should().Equal("AMI 1.2", "–");
        Item(report, "battery", "battery").Detail!.Key.Should().Be("monitoring.detail.battery.none");
    }

    [Theory]
    [InlineData(50_000L, 45_000L, ReportStatus.Good)]
    [InlineData(50_000L, 25_000L, ReportStatus.Warning)]
    [InlineData(null, 25_000L, ReportStatus.Unknown)]
    [InlineData(50_000L, null, ReportStatus.Unknown)]
    public void Battery_wear_is_only_reported_when_both_capacities_are_known(long? design, long? full, ReportStatus expected)
    {
        var item = HardwareInventoryReport.Batteries([new BatteryInfo("Bat", design, full)]).Single();

        item.Status.Should().Be(expected);
        (item.Remedy is not null).Should().Be(expected == ReportStatus.Warning);
        item.RemedyUri.Should().BeNull();
    }

    [Fact]
    public void The_report_is_a_machine_scoped_monitoring_report()
    {
        var descriptor = MonitoringModule.Reports.Single().Descriptor;

        descriptor.Id.Value.Should().Be(MonitoringModule.Inventory);
        descriptor.Category.Should().Be(ActionCategory.Monitoring);
        descriptor.Scope.Should().Be(ActionScope.Machine);
    }

    [Fact]
    public async Task A_missing_probe_is_an_engine_error_not_an_empty_report()
    {
        var act = () => MonitoringModule.Reports.Single().GenerateAsync(Environment(null), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    internal static ReportEnvironment Environment(IHardwareInventoryProbe? hardware) =>
        new(
            new AnalysisContext(new InMemoryFileSystem(), new InMemoryRegistry(), TestOs.Win11Pro24H2, new FakeClock(Now), TestOs.StandardUser),
            new UserFolders(@"C:\Users\u", @"C:\Users\u\AppData\Local", @"C:\Users\u\AppData\Roaming"),
            new SystemFolders(@"C:\Windows", @"C:\ProgramData"),
            new SystemProbes(new FakeSignatureVerifier(), new FakeSecurityProbe(), Hardware: hardware));

    private static Task<Report> GenerateAsync(HardwareInventory inventory) =>
        MonitoringModule.Reports.Single().GenerateAsync(Environment(new FixedInventory(inventory)), CancellationToken.None);

    private static ReportItem Item(Report report, string section, string key) =>
        report.Sections.Single(s => s.Key == section).Items.Single(i => i.Key == key);

    internal sealed class FixedInventory(HardwareInventory inventory) : IHardwareInventoryProbe
    {
        public HardwareInventory Read() => inventory;
    }
}
