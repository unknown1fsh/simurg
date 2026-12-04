using System.Collections.Concurrent;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;

namespace SsayCare.Engine.Commands;

internal sealed record CachedAnalysis(string OwnerSid, IMaintenanceAction Action, AnalysisResult Result, DateTimeOffset CreatedAt);

/// <summary>
/// Engine'in kendi ürettiği analizler. Apply yalnızca buradaki bulgulara atıfla çalışır (ADR-0005); bir analiz
/// yalnızca sahibi tarafından, TTL içinde ve bir kez uygulanabilir.
/// </summary>
internal sealed class AnalysisCache(IClock clock, TimeSpan timeToLive, int maxPerOwner = 32)
{
    private readonly ConcurrentDictionary<AnalysisId, CachedAnalysis> _entries = new();

    public void Store(string ownerSid, IMaintenanceAction action, AnalysisResult result)
    {
        Evict();
        var owned = _entries.Where(e => e.Value.OwnerSid == ownerSid).OrderBy(e => e.Value.CreatedAt).ToList();
        foreach (var stale in owned.Take(Math.Max(0, owned.Count - maxPerOwner + 1)))
        {
            _entries.TryRemove(stale.Key, out _);
        }

        _entries[result.Id] = new CachedAnalysis(ownerSid, action, result, clock.UtcNow);
    }

    public CachedAnalysis? Get(AnalysisId id, string ownerSid)
    {
        Evict();
        return _entries.TryGetValue(id, out var entry) && entry.OwnerSid == ownerSid ? entry : null;
    }

    public CachedAnalysis? Take(AnalysisId id, string ownerSid)
    {
        var entry = Get(id, ownerSid);
        return entry is not null && _entries.TryRemove(id, out _) ? entry : null;
    }

    private void Evict()
    {
        var cutoff = clock.UtcNow - timeToLive;
        foreach (var expired in _entries.Where(e => e.Value.CreatedAt < cutoff))
        {
            _entries.TryRemove(expired.Key, out _);
        }
    }
}
