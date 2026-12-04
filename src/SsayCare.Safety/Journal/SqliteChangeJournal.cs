using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Serialization;

namespace SsayCare.Safety.Journal;

/// <summary>
/// SQLite tabanlı write-ahead changeset günlüğü (ADR-0006). Her yazma kendi işleminde ve
/// <c>synchronous=FULL</c> ile diske indirilir; <see cref="PrepareAsync"/> döndüğünde kayıt çökmeye dayanıklıdır.
/// </summary>
public sealed class SqliteChangeJournal : IChangeJournal
{
    private readonly string _connectionString;
    private readonly IClock _clock;

    private SqliteChangeJournal(string connectionString, IClock clock)
    {
        _connectionString = connectionString;
        _clock = clock;
    }

    public static async Task<SqliteChangeJournal> OpenAsync(string databasePath, IClock clock, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(databasePath);
        ArgumentNullException.ThrowIfNull(clock);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString();

        var journal = new SqliteChangeJournal(connectionString, clock);
        await journal.MigrateAsync(ct).ConfigureAwait(false);
        return journal;
    }

    public async Task<ChangesetId> BeginChangesetAsync(ChangesetInfo info, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(info);
        var id = ChangesetId.New();
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO changesets (id, action_id, analysis_id, scope, initiated_by, started_at)
            VALUES ($id, $action, $analysis, $scope, $by, $at)
            """;
        command.Parameters.AddWithValue("$id", id.ToString());
        command.Parameters.AddWithValue("$action", info.Action.Value);
        command.Parameters.AddWithValue("$analysis", info.Analysis.ToString());
        command.Parameters.AddWithValue("$scope", info.Scope.ToString());
        command.Parameters.AddWithValue("$by", info.InitiatedBySid);
        command.Parameters.AddWithValue("$at", Format(_clock.UtcNow));
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return id;
    }

    public async Task<IPreparedChange> PrepareAsync(ChangesetId changeset, ChangeRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var json = JsonSerializer.Serialize(record, CoreJsonContext.Default.ChangeRecord);

        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        var summary = await ReadChangesetAsync(connection, transaction, changeset, ct).ConfigureAwait(false)
                      ?? throw new JournalException($"Changeset {changeset} does not exist.");
        if (summary.CompletedAt is not null)
        {
            throw new JournalException($"Changeset {changeset} is already completed.");
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO entries (changeset_id, sequence, record_json, state, prepared_at)
            VALUES ($cs, (SELECT COALESCE(MAX(sequence), 0) + 1 FROM entries WHERE changeset_id = $cs), $json, $state, $at)
            RETURNING id
            """;
        command.Parameters.AddWithValue("$cs", changeset.ToString());
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$state", nameof(ChangeState.Prepared));
        command.Parameters.AddWithValue("$at", Format(_clock.UtcNow));
        var entryId = (long)(await command.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        await transaction.CommitAsync(ct).ConfigureAwait(false);

        return new PreparedChange(this, entryId, record);
    }

    public async Task SetEntryStateAsync(long entryId, ChangeState state, string? errorMessage, CancellationToken ct)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        await using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT state FROM entries WHERE id = $id";
            read.Parameters.AddWithValue("$id", entryId);
            var current = await read.ExecuteScalarAsync(ct).ConfigureAwait(false) as string
                          ?? throw new JournalException($"Journal entry {entryId} does not exist.");
            ChangeStateMachine.EnsureAllowed(Enum.Parse<ChangeState>(current), state);
        }

        await using (var write = connection.CreateCommand())
        {
            write.Transaction = transaction;
            write.CommandText = "UPDATE entries SET state = $state, completed_at = $at, error = $error WHERE id = $id";
            write.Parameters.AddWithValue("$state", state.ToString());
            write.Parameters.AddWithValue("$at", Format(_clock.UtcNow));
            write.Parameters.AddWithValue("$error", (object?)errorMessage ?? DBNull.Value);
            write.Parameters.AddWithValue("$id", entryId);
            await write.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task CompleteChangesetAsync(ChangesetId changeset, ChangesetOutcome outcome, CancellationToken ct)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        var summary = await ReadChangesetAsync(connection, transaction, changeset, ct).ConfigureAwait(false)
                      ?? throw new JournalException($"Changeset {changeset} does not exist.");
        ChangeStateMachine.EnsureOutcomeAllowed(summary.Outcome, outcome);

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE changesets SET outcome = $outcome, completed_at = $at WHERE id = $id";
        command.Parameters.AddWithValue("$outcome", outcome.ToString());
        command.Parameters.AddWithValue("$at", Format(_clock.UtcNow));
        command.Parameters.AddWithValue("$id", changeset.ToString());
        await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    public async Task<ChangesetSummary?> GetChangesetAsync(ChangesetId changeset, CancellationToken ct)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        return await ReadChangesetAsync(connection, null, changeset, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ChangeEntry>> GetEntriesAsync(ChangesetId changeset, CancellationToken ct)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, sequence, record_json, state, prepared_at, completed_at, error
            FROM entries WHERE changeset_id = $cs ORDER BY sequence
            """;
        command.Parameters.AddWithValue("$cs", changeset.ToString());
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);

        var result = new List<ChangeEntry>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var record = JsonSerializer.Deserialize(reader.GetString(2), CoreJsonContext.Default.ChangeRecord)
                         ?? throw new JournalException($"Entry {reader.GetInt64(0)} has an empty record.");
            result.Add(new ChangeEntry(
                reader.GetInt64(0),
                changeset,
                reader.GetInt32(1),
                record,
                Enum.Parse<ChangeState>(reader.GetString(3)),
                Parse(reader.GetString(4)),
                reader.IsDBNull(5) ? null : Parse(reader.GetString(5)),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return result;
    }

    public Task<IReadOnlyList<ChangesetSummary>> ListChangesetsAsync(int limit, CancellationToken ct) =>
        QueryChangesetsAsync("1 = 1", Math.Clamp(limit, 1, 1000), ct);

    public Task<IReadOnlyList<ChangesetSummary>> FindInterruptedAsync(CancellationToken ct) =>
        QueryChangesetsAsync($"c.completed_at IS NULL OR c.outcome = '{nameof(ChangesetOutcome.Interrupted)}'", 1000, ct);

    private async Task<IReadOnlyList<ChangesetSummary>> QueryChangesetsAsync(string where, int limit, CancellationToken ct)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // 'where' yalnızca bu sınıftaki sabit ifadelerden gelir.
        command.CommandText = $"{SelectChangeset} WHERE {where} GROUP BY c.id ORDER BY c.started_at DESC LIMIT $limit";
#pragma warning restore CA2100
        command.Parameters.AddWithValue("$limit", limit);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var result = new List<ChangesetSummary>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result.Add(ReadSummary(reader));
        }

        return result;
    }

    private const string SelectChangeset = """
        SELECT c.id, c.action_id, c.scope, c.initiated_by, c.started_at, c.completed_at, c.outcome, COUNT(e.id)
        FROM changesets c LEFT JOIN entries e ON e.changeset_id = c.id
        """;

    private static async Task<ChangesetSummary?> ReadChangesetAsync(SqliteConnection connection, SqliteTransaction? transaction, ChangesetId id, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"{SelectChangeset} WHERE c.id = $id GROUP BY c.id";
        command.Parameters.AddWithValue("$id", id.ToString());
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadSummary(reader) : null;
    }

    private static ChangesetSummary ReadSummary(SqliteDataReader reader) =>
        new(
            ChangesetId.Parse(reader.GetString(0)),
            new ActionId(reader.GetString(1)),
            Enum.Parse<ActionScope>(reader.GetString(2)),
            reader.GetString(3),
            Parse(reader.GetString(4)),
            reader.IsDBNull(5) ? null : Parse(reader.GetString(5)),
            reader.IsDBNull(6) ? null : Enum.Parse<ChangesetOutcome>(reader.GetString(6)),
            reader.GetInt32(7));

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken ct)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(ct).ConfigureAwait(false);
            await using var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA journal_mode = WAL; PRAGMA synchronous = FULL; PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
            await pragma.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task MigrateAsync(CancellationToken ct)
    {
        await using var connection = await OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        await using (var version = connection.CreateCommand())
        {
            version.Transaction = transaction;
            version.CommandText = "PRAGMA user_version";
            var current = Convert.ToInt32(await version.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
            if (current > JournalSchema.Migrations.Count)
            {
                throw new JournalException($"Journal schema {current} is newer than this build supports ({JournalSchema.Migrations.Count}).");
            }

            for (var i = current; i < JournalSchema.Migrations.Count; i++)
            {
                await using var migrate = connection.CreateCommand();
                migrate.Transaction = transaction;
#pragma warning disable CA2100 // Migration betikleri derleme zamanı sabitleridir.
                migrate.CommandText = $"{JournalSchema.Migrations[i]}\nPRAGMA user_version = {i + 1};";
#pragma warning restore CA2100
                await migrate.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    private static string Format(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset Parse(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private sealed class PreparedChange(SqliteChangeJournal journal, long entryId, ChangeRecord record) : IPreparedChange
    {
        private bool _settled;

        public long EntryId { get; } = entryId;

        public ChangeRecord Record { get; } = record;

        public async Task CommitAsync(CancellationToken ct)
        {
            await journal.SetEntryStateAsync(EntryId, ChangeState.Applied, null, ct).ConfigureAwait(false);
            _settled = true;
        }

        public async Task FailAsync(string errorMessage, CancellationToken ct)
        {
            await journal.SetEntryStateAsync(EntryId, ChangeState.Failed, errorMessage, ct).ConfigureAwait(false);
            _settled = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (!_settled)
            {
                // Uygulanmadan bırakılan hazırlık: iptal ya da uygulama öncesi hata.
                await journal.SetEntryStateAsync(EntryId, ChangeState.NotApplied, null, CancellationToken.None).ConfigureAwait(false);
                _settled = true;
            }
        }
    }
}
