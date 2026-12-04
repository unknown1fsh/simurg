using System.Globalization;
using System.Management;
using SsayCare.Core.Ports;

namespace SsayCare.Platform.Storage;

/// <summary>
/// Sabit birimlerin medya tipi ve sağlığı: <c>root\Microsoft\Windows\Storage</c> (MSFT_Partition → MSFT_PhysicalDisk →
/// MSFT_StorageReliabilityCounter). Birden çok fiziksel diske yayılan birimler (Storage Spaces) eşleşmez ve medya tipi
/// "bilinmiyor" döner; böylece yanlış optimizasyon seçilmez.
/// </summary>
public sealed class WindowsStorageInfo : IStorageInfo
{
    private const string Scope = @"root\Microsoft\Windows\Storage";

    public IReadOnlyList<VolumeHealth> GetFixedVolumes()
    {
        var disks = ReadPhysicalDisks();
        var partitions = ReadPartitionDisks();
        var volumes = new List<VolumeHealth>();

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
            {
                continue;
            }

            var letter = char.ToUpperInvariant(drive.Name[0]);
            var disk = partitions.TryGetValue(letter, out var number) ? disks.GetValueOrDefault(number) : null;
            volumes.Add(disk is null
                ? new VolumeHealth(letter, MediaKind.Unknown, null, null, null, null, null, drive.TotalSize)
                : disk with { DriveLetter = letter, SizeBytes = drive.TotalSize });
        }

        return volumes;
    }

    private static Dictionary<char, string> ReadPartitionDisks()
    {
        var result = new Dictionary<char, string>();
        foreach (var partition in Query("SELECT DriveLetter, DiskNumber FROM MSFT_Partition"))
        {
            using (partition)
            {
                if (partition["DriveLetter"] is char letter && letter != '\0' && partition["DiskNumber"] is uint disk)
                {
                    result[char.ToUpperInvariant(letter)] = disk.ToString(CultureInfo.InvariantCulture);
                }
            }
        }

        return result;
    }

    private static Dictionary<string, VolumeHealth> ReadPhysicalDisks()
    {
        var result = new Dictionary<string, VolumeHealth>(StringComparer.Ordinal);
        foreach (var disk in Query("SELECT * FROM MSFT_PhysicalDisk"))
        {
            using (disk)
            {
                if (disk["DeviceId"] is not string id)
                {
                    continue;
                }

                var media = disk["MediaType"] switch
                {
                    (ushort)3 => MediaKind.Hdd,
                    (ushort)4 => MediaKind.Ssd,
                    _ => MediaKind.Unknown,
                };
                var health = disk["HealthStatus"] switch
                {
                    (ushort)0 => "Healthy",
                    (ushort)1 => "Warning",
                    (ushort)2 => "Unhealthy",
                    _ => null,
                };
                var (temperature, wear, readErrors) = ReadReliability(disk);
                result[id] = new VolumeHealth('?', media, disk["FriendlyName"] as string, health, temperature, wear, readErrors, 0);
            }
        }

        return result;
    }

    /// <summary>Sürücü bildirmiyorsa (çoğu USB/RAID denetleyici) değerler <c>null</c> kalır; tahmin yapılmaz.</summary>
    private static (int? Temperature, int? Wear, long? ReadErrors) ReadReliability(ManagementObject disk)
    {
        try
        {
            foreach (var counter in disk.GetRelated("MSFT_StorageReliabilityCounter").Cast<ManagementObject>())
            {
                using (counter)
                {
                    int? temperature = counter["Temperature"] is ushort t && t > 0 ? t : null;
                    int? wear = counter["Wear"] is byte w ? w : null;
                    long? readErrors = counter["ReadErrorsTotal"] is ulong r ? (long)r : null;
                    return (temperature, wear, readErrors);
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // Güvenilirlik sayaçları yönetici ister ve bazı sürücülerde yoktur.
        }

        return (null, null, null);
    }

    private static List<ManagementObject> Query(string wql)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope, wql);
            using var results = searcher.Get();
            return results.Cast<ManagementObject>().ToList();
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return [];
        }
    }
}
