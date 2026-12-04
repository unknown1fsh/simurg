using System.IO;
using System.Runtime.InteropServices;
using SsayCare.App.Infrastructure;

namespace SsayCare.App.Services;

public sealed record SystemSample(double CpuPercent, double MemoryPercent, long SystemDriveFreeBytes);

/// <summary>
/// Yüzen butonun mini durum kartı için ucuz ölçüm: CPU (GetSystemTimes farkı), bellek yükü, sistem sürücüsü boş alanı.
/// Yalnızca kart açıkken örneklenir (CLAUDE.md §6.8: UI gizliyken örnekleme durur). Ayrıntılı izleme Faz 3/İzleme modülünde.
/// </summary>
public sealed class SystemSnapshot
{
    private long _lastIdle;
    private long _lastTotal;

    public SystemSample Sample()
    {
        double cpu = 0;
        if (NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            // Çekirdek süresi boşta süresini içerir.
            var total = kernel + user;
            var totalDelta = total - _lastTotal;
            var idleDelta = idle - _lastIdle;
            if (_lastTotal != 0 && totalDelta > 0)
            {
                cpu = Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
            }

            _lastIdle = idle;
            _lastTotal = total;
        }

        var memory = new NativeMethods.MemoryStatusEx { Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatusEx>() };
        var memoryLoad = NativeMethods.GlobalMemoryStatusEx(ref memory) ? memory.MemoryLoad : 0;

        long free = 0;
        try
        {
            free = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Ölçülemeyen değer 0 değil, "yok" gösterilmeli; kart bunu boş bırakır.
            free = -1;
        }

        return new SystemSample(cpu, memoryLoad, free);
    }
}
