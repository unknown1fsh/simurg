using Microsoft.Data.Sqlite;
using SsayCare.Core.Ports;
using SsayCare.Safety.Metrics;
using SsayCare.Testing;

namespace SsayCare.Safety.Tests.Metrics;

public sealed class SqliteMetricsStoreTests : IDisposable
{
    private const string Alice = "S-1-5-21-1-1-1-1001";
    private const string Bob = "S-1-5-21-1-1-1-1002";
    private static readonly DateTimeOffset Start = new(2026, 11, 1, 8, 0, 0, TimeSpan.FromHours(3));

    private readonly TempDirectory _temp = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Fact]
    public async Task Samples_round_trip_per_user_in_time_order_and_unmeasured_fields_stay_null()
    {
        var store = await SqliteMetricsStore.OpenAsync(_temp.Combine("data", "metrics.db"), CancellationToken.None);
        var later = new MetricSample(Start.AddHours(2), 10, 3, 20_000, 100, 4096, 87);
        var earlier = new MetricSample(Start, null, null, null, null, null, null);
        await store.RecordAsync(Alice, later, CancellationToken.None);
        await store.RecordAsync(Alice, earlier, CancellationToken.None);
        await store.RecordAsync(Bob, later with { HealthScore = 40 }, CancellationToken.None);

        var list = await store.ListAsync(Alice, Start.AddMinutes(-1), CancellationToken.None);

        list.Should().HaveCount(2);
        list[0].At.Should().Be(earlier.At);
        list[0].SystemDriveFreeBytes.Should().BeNull();
        list[1].Should().Be(later with { At = later.At.ToUniversalTime() });
        (await store.LatestAsync(Alice, CancellationToken.None))!.HealthScore.Should().Be(87);
        (await store.LatestAsync("S-1-5-21-9", CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Prune_removes_only_samples_older_than_the_cutoff()
    {
        var path = _temp.Combine("metrics.db");
        var store = await SqliteMetricsStore.OpenAsync(path, CancellationToken.None);
        await store.RecordAsync(Alice, new MetricSample(Start, 1, 1, 1, 1, 1, 1), CancellationToken.None);
        await store.RecordAsync(Alice, new MetricSample(Start.AddDays(100), 1, 1, 1, 1, 1, 1), CancellationToken.None);

        (await store.PruneAsync(Start.AddDays(10), CancellationToken.None)).Should().Be(1);

        var reopened = await SqliteMetricsStore.OpenAsync(path, CancellationToken.None);
        (await reopened.ListAsync(Alice, DateTimeOffset.MinValue, CancellationToken.None)).Should().ContainSingle();
    }
}
