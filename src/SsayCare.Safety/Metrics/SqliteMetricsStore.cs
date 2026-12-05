using System.Globalization;
using Microsoft.Data.Sqlite;
using SsayCare.Core.Ports;

namespace SsayCare.Safety.Metrics;

/// <summary>
/// Ölçüm geçmişi (ADR-0021 §4). Journal'dan ayrı veritabanıdır: geçmiş silinse ya da bozulsa geri alma kayıtları etkilenmez.
/// Aynı SQLite altyapısı kullanıldığı için Safety katmanındadır.
/// </summary>
public sealed class SqliteMetricsStore : IMetricsStore
{
    private readonly string _connectionString;

    private SqliteMetricsStore(string connectionString) => _connectionString = connectionString;

    public static async Task<SqliteMetricsStore> OpenAsync(string databasePath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        var store = new SqliteMetricsStore(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString());

        await using var connection = await store.OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS samples (
                sid TEXT NOT NULL,
                at TEXT NOT NULL,
                free_bytes INTEGER NULL,
                startup_items INTEGER NULL,
                boot_ms INTEGER NULL,
                processes INTEGER NULL,
                committed_bytes INTEGER NULL,
                score INTEGER NULL
            );
            CREATE INDEX IF NOT EXISTS samples_sid_at ON samples (sid, at);
            """;
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return store;
    }

    public async Task RecordAsync(string sid, MetricSample sample, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(sid);
        ArgumentNullException.ThrowIfNull(sample);
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO samples (sid, at, free_bytes, startup_items, boot_ms, processes, committed_bytes, score)
            VALUES ($sid, $at, $free, $startup, $boot, $processes, $committed, $score)
            """;
        command.Parameters.AddWithValue("$sid", sid);
        command.Parameters.AddWithValue("$at", Format(sample.At));
        command.Parameters.AddWithValue("$free", (object?)sample.SystemDriveFreeBytes ?? DBNull.Value);
        command.Parameters.AddWithValue("$startup", (object?)sample.StartupItems ?? DBNull.Value);
        command.Parameters.AddWithValue("$boot", (object?)sample.LastBootMs ?? DBNull.Value);
        command.Parameters.AddWithValue("$processes", (object?)sample.ProcessCount ?? DBNull.Value);
        command.Parameters.AddWithValue("$committed", (object?)sample.CommittedBytes ?? DBNull.Value);
        command.Parameters.AddWithValue("$score", (object?)sample.HealthScore ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<MetricSample?> LatestAsync(string sid, CancellationToken ct)
    {
        var list = await QueryAsync("SELECT * FROM samples WHERE sid = $sid ORDER BY at DESC LIMIT 1", sid, null, ct).ConfigureAwait(false);
        return list.Count > 0 ? list[0] : null;
    }

    public Task<IReadOnlyList<MetricSample>> ListAsync(string sid, DateTimeOffset from, CancellationToken ct) =>
        QueryAsync("SELECT * FROM samples WHERE sid = $sid AND at >= $from ORDER BY at", sid, from, ct);

    public async Task<int> PruneAsync(DateTimeOffset before, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM samples WHERE at < $before";
        command.Parameters.AddWithValue("$before", Format(before));
        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<MetricSample>> QueryAsync(string sql, string sid, DateTimeOffset? from, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(sid);
        await using var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$sid", sid);
        if (from is { } f)
        {
            command.Parameters.AddWithValue("$from", Format(f));
        }

        var list = new List<MetricSample>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new MetricSample(
                DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                Long(reader, 2),
                (int?)Long(reader, 3),
                (int?)Long(reader, 4),
                (int?)Long(reader, 5),
                Long(reader, 6),
                (int?)Long(reader, 7)));
        }

        return list;
    }

    private static long? Long(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);

    // Sabit genişlikli UTC: metin karşılaştırması zaman sırasıyla aynıdır.
    private static string Format(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct).ConfigureAwait(false);
        return connection;
    }
}
