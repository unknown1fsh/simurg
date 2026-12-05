using SsayCare.Core.Reports;

namespace SsayCare.Modules.Monitoring;

/// <summary>İzleme modülünün Engine tarafı: salt okuma donanım envanteri. Canlı ölçüm kullanıcı sürecindedir (ADR-0021 §8).</summary>
public static class MonitoringModule
{
    public const string Inventory = "monitoring.inventory";

    public static IReadOnlyList<IReportProvider> Reports { get; } = [new HardwareInventoryReport()];
}
