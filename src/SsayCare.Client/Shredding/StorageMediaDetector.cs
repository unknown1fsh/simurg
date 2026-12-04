using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SsayCare.Client.Shredding;

/// <summary>
/// IOCTL_STORAGE_QUERY_PROPERTY / StorageDeviceSeekPenaltyProperty ile birimin diskinde arama gecikmesi var mı (HDD) yok mu
/// (SSD). Sorgu yetki istemez (erişim hakkı 0 ile açılır). Birden çok diske yayılan birimlerde ya da sürücü bildirmezse
/// Unknown döner; UI bunu "SSD olabilir" diye ele alır.
/// </summary>
public sealed partial class StorageMediaDetector : IStorageMediaDetector
{
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const int StorageDeviceSeekPenaltyProperty = 7;
    private const uint ShareReadWrite = 3;
    private const uint OpenExisting = 3;

    public unsafe StorageMedia Detect(string volumeRoot)
    {
        ArgumentNullException.ThrowIfNull(volumeRoot);
        if (volumeRoot.Length < 2 || volumeRoot[1] != ':' || !char.IsAsciiLetter(volumeRoot[0]))
        {
            return StorageMedia.Unknown;
        }

        using var handle = CreateFileW(@"\\.\" + volumeRoot[..2], 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return StorageMedia.Unknown;
        }

        var query = stackalloc int[3] { StorageDeviceSeekPenaltyProperty, 0, 0 };
        var descriptor = stackalloc byte[12];
        if (!DeviceIoControl(handle, IoctlStorageQueryProperty, query, 12, descriptor, 12, out var returned, IntPtr.Zero) || returned < 9)
        {
            return StorageMedia.Unknown;
        }

        // DEVICE_SEEK_PENALTY_DESCRIPTOR { DWORD Version; DWORD Size; BOOLEAN IncursSeekPenalty; }
        return descriptor[8] != 0 ? StorageMedia.Hdd : StorageMedia.Ssd;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint returned, IntPtr overlapped);
}
