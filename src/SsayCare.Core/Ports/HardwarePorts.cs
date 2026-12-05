namespace SsayCare.Core.Ports;

public sealed record ProcessorInfo(string Name, int? Cores, int? LogicalProcessors, int? MaxClockMhz);

public sealed record GpuInfo(string Name, string? DriverVersion, DateTimeOffset? DriverDate);

/// <param name="Slot">Anakarttaki yuva etiketi (ör. DIMM A1); okunamazsa null.</param>
public sealed record MemoryModuleInfo(long CapacityBytes, int? SpeedMts, string? Manufacturer, string? PartNumber, string? Slot);

public sealed record BoardInfo(string? Manufacturer, string? Product, string? BiosVendor, string? BiosVersion, DateTimeOffset? BiosDate);

public enum DiskMedia
{
    Unknown,
    Hdd,
    Ssd,
}

public sealed record PhysicalDiskInfo(string Name, long SizeBytes, DiskMedia Media, string? Bus);

/// <param name="DesignCapacityMwh">Üretici tasarım kapasitesi.</param>
/// <param name="FullChargeCapacityMwh">Bugünkü tam şarj kapasitesi; ikisinin oranı pil yıpranmasıdır.</param>
public sealed record BatteryInfo(string? Name, long? DesignCapacityMwh, long? FullChargeCapacityMwh);

/// <summary>
/// Donanım envanteri (CLAUDE.md §6.8, ADR-0021 §8). Her liste ayrı okunur: <c>null</c> = okunamadı, boş = yok
/// (ör. masaüstünde pil). Sıcaklık/fan bilgisi yoktur (sürücü gerektirir).
/// </summary>
public sealed record HardwareInventory(
    IReadOnlyList<ProcessorInfo>? Processors,
    IReadOnlyList<GpuInfo>? Gpus,
    IReadOnlyList<MemoryModuleInfo>? Memory,
    BoardInfo? Board,
    IReadOnlyList<PhysicalDiskInfo>? Disks,
    IReadOnlyList<BatteryInfo>? Batteries);

public interface IHardwareInventoryProbe
{
    HardwareInventory Read();
}
