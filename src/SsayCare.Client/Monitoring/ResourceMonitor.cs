using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using SsayCare.Client.Interop;

namespace SsayCare.Client.Monitoring;

/// <summary>Bir anlık ölçüm. Ölçülemeyen değer <c>null</c>'dır (ilk örnekte hız ve disk değerleri henüz yoktur).</summary>
public sealed record LiveSample(
    double CpuPercent,
    double MemoryPercent,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    double? DiskBusyPercent,
    long? NetworkBytesPerSecond);

/// <summary>
/// Gerçek zamanlı izleme (ADR-0021 §8): CPU <c>GetSystemTimes</c>, bellek <c>GlobalMemoryStatusEx</c>, disk PDH
/// <c>% Idle Time</c>, ağ arayüz sayaçları. Çağıran örnekleme aralığını belirler (2 sn) ve sayfa gizliyken çağırmaz.
/// Sıcaklık/fan yok: sürücü gerektirir (ADR-0021 §8).
/// </summary>
public sealed partial class ResourceMonitor : IDisposable
{
    private const uint PdhFormatDouble = 0x00000200;
    private const uint PdhFormatNoCap100 = 0x00008000;

    private readonly TimeProvider _time;
    private nint _query;
    private nint _diskIdle;
    private long _lastIdle;
    private long _lastTotal;
    private long? _lastNetworkBytes;
    private long _lastNetworkTicks;

    public ResourceMonitor(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        if (PdhOpenQueryW(null, 0, out var query) == 0)
        {
            _query = query;
            if (PdhAddEnglishCounterW(_query, @"\PhysicalDisk(_Total)\% Idle Time", 0, out var counter) == 0)
            {
                _diskIdle = counter;
            }
        }
    }

    public LiveSample Sample()
    {
        var cpu = Cpu();
        var memory = new NativeMethods.MemoryStatusEx { Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatusEx>() };
        var hasMemory = NativeMethods.GlobalMemoryStatusEx(ref memory);
        var total = hasMemory ? (long)memory.TotalPhys : 0;
        var used = hasMemory ? (long)(memory.TotalPhys - memory.AvailPhys) : 0;
        return new LiveSample(cpu, hasMemory ? memory.MemoryLoad : 0, used, total, DiskBusy(), Network());
    }

    public void Dispose()
    {
        if (_query != 0)
        {
            _ = PdhCloseQuery(_query);
            _query = 0;
            _diskIdle = 0;
        }
    }

    private double Cpu()
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return 0;
        }

        // Çekirdek süresi boşta süresini içerir.
        var total = kernel + user;
        var totalDelta = total - _lastTotal;
        var idleDelta = idle - _lastIdle;
        var cpu = _lastTotal != 0 && totalDelta > 0 ? Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100) : 0;
        _lastIdle = idle;
        _lastTotal = total;
        return cpu;
    }

    private double? DiskBusy()
    {
        if (_diskIdle == 0 || PdhCollectQueryData(_query) != 0)
        {
            return null;
        }

        return PdhGetFormattedCounterValue(_diskIdle, PdhFormatDouble | PdhFormatNoCap100, out _, out var value) == 0 && value.Status == 0
            ? Math.Clamp(100 - value.Value, 0, 100)
            : null;
    }

    private long? Network()
    {
        long bytes = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus == OperationalStatus.Up && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                {
                    var stats = nic.GetIPStatistics();
                    bytes += stats.BytesReceived + stats.BytesSent;
                }
            }
        }
        catch (NetworkInformationException)
        {
            return null;
        }

        var now = _time.GetTimestamp();
        long? rate = null;
        if (_lastNetworkBytes is { } last && bytes >= last)
        {
            var seconds = _time.GetElapsedTime(_lastNetworkTicks, now).TotalSeconds;
            rate = seconds > 0 ? (long)((bytes - last) / seconds) : null;
        }

        _lastNetworkBytes = bytes;
        _lastNetworkTicks = now;
        return rate;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PdhFormattedValue
    {
        [FieldOffset(0)]
        public uint Status;

        [FieldOffset(8)]
        public double Value;
    }

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhOpenQueryW(string? dataSource, nint userData, out nint query);

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCollectQueryData(nint query);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out PdhFormattedValue value);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCloseQuery(nint query);
}
