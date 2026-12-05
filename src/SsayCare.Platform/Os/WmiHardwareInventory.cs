using System.Globalization;
using System.Management;
using SsayCare.Core.Ports;

namespace SsayCare.Platform.Os;

/// <summary>
/// WMI ile donanım envanteri (salt okuma). Her sınıf ayrı sorgulanır; biri başarısız olursa yalnızca o bölüm "okunamadı" olur.
/// </summary>
/// <remarks>
/// DOĞRULA: Pil kapasiteleri <c>root\wmi</c> altındaki <c>BatteryStaticData</c> / <c>BatteryFullChargedCapacity</c> sınıflarından
/// okunur; bazı dizüstü sürücüleri bu sınıfları doldurmaz (o zaman kapasite boş kalır, tahmin edilmez).
/// </remarks>
public sealed class WmiHardwareInventory : IHardwareInventoryProbe
{
    private const string Cimv2 = @"root\cimv2";
    private const string Storage = @"root\Microsoft\Windows\Storage";
    private const string Wmi = @"root\wmi";

    public HardwareInventory Read() => new(
        Try(Processors),
        Try(Gpus),
        Try(Memory),
        TryOne(Board),
        Try(Disks),
        Try(Batteries));

    private static List<ProcessorInfo> Processors() =>
        [.. Query(Cimv2, "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor")
            .Select(static o => new ProcessorInfo(Text(o, "Name") ?? "?", Int(o, "NumberOfCores"), Int(o, "NumberOfLogicalProcessors"), Int(o, "MaxClockSpeed")))];

    private static List<GpuInfo> Gpus() =>
        [.. Query(Cimv2, "SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController")
            .Select(static o => new GpuInfo(Text(o, "Name") ?? "?", Text(o, "DriverVersion"), Date(o, "DriverDate")))];

    private static List<MemoryModuleInfo> Memory() =>
        [.. Query(Cimv2, "SELECT Capacity, ConfiguredClockSpeed, Speed, Manufacturer, PartNumber, DeviceLocator FROM Win32_PhysicalMemory")
            .Select(static o => new MemoryModuleInfo(
                Long(o, "Capacity") ?? 0,
                Int(o, "ConfiguredClockSpeed") is > 0 and var configured ? configured : Int(o, "Speed"),
                Text(o, "Manufacturer"),
                Text(o, "PartNumber"),
                Text(o, "DeviceLocator")))];

    private static BoardInfo? Board()
    {
        var board = Query(Cimv2, "SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        var bios = Query(Cimv2, "SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
        return board is null && bios is null
            ? null
            : new BoardInfo(
                board is null ? null : Text(board, "Manufacturer"),
                board is null ? null : Text(board, "Product"),
                bios is null ? null : Text(bios, "Manufacturer"),
                bios is null ? null : Text(bios, "SMBIOSBIOSVersion"),
                bios is null ? null : Date(bios, "ReleaseDate"));
    }

    private static List<PhysicalDiskInfo> Disks() =>
        [.. Query(Storage, "SELECT FriendlyName, Size, MediaType, BusType FROM MSFT_PhysicalDisk")
            .Select(static o => new PhysicalDiskInfo(
                Text(o, "FriendlyName") ?? "?",
                Long(o, "Size") ?? 0,
                Int(o, "MediaType") switch { 3 => DiskMedia.Hdd, 4 => DiskMedia.Ssd, _ => DiskMedia.Unknown },
                Bus(Int(o, "BusType"))))];

    private static List<BatteryInfo> Batteries()
    {
        var names = Query(Cimv2, "SELECT Name FROM Win32_Battery").Select(static o => Text(o, "Name")).ToList();
        if (names.Count == 0)
        {
            return [];
        }

        var design = Optional(() => Query(Wmi, "SELECT DesignedCapacity FROM BatteryStaticData").Select(static o => Long(o, "DesignedCapacity")).ToList());
        var full = Optional(() => Query(Wmi, "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity").Select(static o => Long(o, "FullChargedCapacity")).ToList());
        return [.. names.Select((name, i) => new BatteryInfo(name, design?.ElementAtOrDefault(i), full?.ElementAtOrDefault(i)))];
    }

    // MSFT_PhysicalDisk.BusType değerleri (Storage Management API).
    private static string? Bus(int? type) => type switch
    {
        7 => "USB",
        8 => "RAID",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        17 => "NVMe",
        _ => null,
    };

    private static List<ManagementBaseObject> Query(string scope, string query)
    {
        using var searcher = new ManagementObjectSearcher(scope, query);
        using var results = searcher.Get();
        return [.. results.Cast<ManagementBaseObject>()];
    }

    private static string? Text(ManagementBaseObject o, string name) =>
        o[name]?.ToString()?.Trim() is { Length: > 0 } value ? value : null;

    private static int? Int(ManagementBaseObject o, string name) =>
        o[name] is { } value ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : null;

    private static long? Long(ManagementBaseObject o, string name) =>
        o[name] is { } value ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : null;

    private static DateTimeOffset? Date(ManagementBaseObject o, string name)
    {
        try
        {
            return Text(o, name) is { } dmtf ? new DateTimeOffset(ManagementDateTimeConverter.ToDateTime(dmtf)) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static List<T>? Optional<T>(Func<List<T>> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private static List<T>? Try<T>(Func<List<T>> read) => Optional(read);

    private static T? TryOne<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
