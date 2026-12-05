namespace SsayCare.Client.Monitoring;

/// <summary>
/// Kaynak sömüren süreç uyarısı eşikleri (CLAUDE.md §6.8). Varsayılan kapalı: tray'in boşta bütçesi (&lt; %0,5 CPU)
/// kullanıcı istemeden periyodik süreç taramasıyla harcanmaz.
/// </summary>
public sealed record ResourceAlertSettings
{
    public const int MinCpuPercent = 10;
    public const int MinMinutes = 1;
    public const int MinMemoryMegabytes = 256;

    public bool Enabled { get; init; }

    public int CpuPercent { get; init; } = 80;

    public int Minutes { get; init; } = 5;

    public int MemoryMegabytes { get; init; } = 4096;

    public ResourceAlertSettings Normalized() => this with
    {
        CpuPercent = Math.Clamp(CpuPercent, MinCpuPercent, 100),
        Minutes = Math.Clamp(Minutes, MinMinutes, 120),
        MemoryMegabytes = Math.Clamp(MemoryMegabytes, MinMemoryMegabytes, 1024 * 1024),
    };
}

public enum HogReason
{
    Cpu,
    Memory,
}

/// <param name="Value">CPU yüzdesi ya da MB cinsinden özel bellek.</param>
public sealed record HogAlert(int ProcessId, string Name, HogReason Reason, double Value);

/// <summary>
/// Eşik üstünde <b>sürekli</b> kalan süreci bulur: CPU için kesintisiz <see cref="ResourceAlertSettings.Minutes"/> dakika,
/// bellek için tek örnek yeterlidir. Aynı süreç için aynı nedenle en fazla saatte bir uyarır. Yalnızca bildirir.
/// </summary>
public sealed class ResourceHogDetector(TimeProvider? time = null)
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromHours(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<int, DateTimeOffset> _cpuSince = [];
    private readonly Dictionary<(int, HogReason), DateTimeOffset> _alerted = [];

    public IReadOnlyList<HogAlert> Observe(IReadOnlyList<ProcessSample> samples, ResourceAlertSettings settings)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(settings);
        var limits = settings.Normalized();
        var now = _time.GetUtcNow();
        var alerts = new List<HogAlert>();
        var seen = new HashSet<int>();
        foreach (var sample in samples)
        {
            // 0 = Boşta, 4 = System: kullanıcının kapatabileceği süreç değil.
            if (sample.Id is 0 or 4 || sample.Id == Environment.ProcessId)
            {
                continue;
            }

            seen.Add(sample.Id);
            if (sample.CpuPercent is { } cpu && cpu >= limits.CpuPercent)
            {
                var since = _cpuSince.TryGetValue(sample.Id, out var start) ? start : _cpuSince[sample.Id] = now;
                if (now - since >= TimeSpan.FromMinutes(limits.Minutes) && Allow(sample.Id, HogReason.Cpu, now))
                {
                    alerts.Add(new HogAlert(sample.Id, sample.Name, HogReason.Cpu, Math.Round(cpu)));
                }
            }
            else
            {
                _cpuSince.Remove(sample.Id);
            }

            if (sample.PrivateBytes is { } bytes && bytes >= limits.MemoryMegabytes * 1024L * 1024 && Allow(sample.Id, HogReason.Memory, now))
            {
                alerts.Add(new HogAlert(sample.Id, sample.Name, HogReason.Memory, bytes / (1024 * 1024)));
            }
        }

        foreach (var gone in _cpuSince.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            _cpuSince.Remove(gone);
        }

        return alerts;
    }

    private bool Allow(int id, HogReason reason, DateTimeOffset now)
    {
        if (_alerted.TryGetValue((id, reason), out var last) && now - last < Cooldown)
        {
            return false;
        }

        _alerted[(id, reason)] = now;
        return true;
    }
}
