using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;

namespace SsayCare.Core.Changes;

/// <summary>
/// Bir değişiklik kaydının yaşam döngüsü.
/// Planned → Prepared → Applied → Verified; yan dallar NotApplied, Failed, RolledBack, RollbackFailed.
/// </summary>
public enum ChangeState
{
    Prepared,
    Applied,
    Verified,
    NotApplied,
    Failed,
    RolledBack,
    RollbackFailed,
}

public enum ChangesetOutcome
{
    Completed,
    CompletedWithErrors,
    Cancelled,
    Failed,
    Interrupted,
    RolledBack,
    PartiallyRolledBack,
}

public sealed record ChangesetInfo(ActionId Action, AnalysisId Analysis, ActionScope Scope, string InitiatedBySid);

public sealed record ChangeEntry(
    long EntryId,
    ChangesetId Changeset,
    int Sequence,
    ChangeRecord Record,
    ChangeState State,
    DateTimeOffset PreparedAt,
    DateTimeOffset? CompletedAt,
    string? Error);

public sealed record ChangesetSummary(
    ChangesetId Id,
    ActionId Action,
    ActionScope Scope,
    string InitiatedBySid,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    ChangesetOutcome? Outcome,
    int EntryCount);

/// <summary>Write-ahead değişiklik günlüğü. Uygulamadan önce önce-durum kalıcı olarak yazılır.</summary>
public interface IChangeJournal
{
    Task<ChangesetId> BeginChangesetAsync(ChangesetInfo info, CancellationToken ct);

    /// <summary>Kaydı <see cref="ChangeState.Prepared"/> olarak dayanıklı biçimde yazar. Bu çağrı dönmeden sistem değiştirilemez.</summary>
    Task<IPreparedChange> PrepareAsync(ChangesetId changeset, ChangeRecord record, CancellationToken ct);

    Task CompleteChangesetAsync(ChangesetId changeset, ChangesetOutcome outcome, CancellationToken ct);

    Task SetEntryStateAsync(long entryId, ChangeState state, string? errorMessage, CancellationToken ct);

    Task<ChangesetSummary?> GetChangesetAsync(ChangesetId changeset, CancellationToken ct);

    Task<IReadOnlyList<ChangeEntry>> GetEntriesAsync(ChangesetId changeset, CancellationToken ct);

    Task<IReadOnlyList<ChangesetSummary>> ListChangesetsAsync(int limit, CancellationToken ct);

    /// <summary>Tamamlanmamış (çökme/elektrik kesintisi) changeset'ler.</summary>
    Task<IReadOnlyList<ChangesetSummary>> FindInterruptedAsync(CancellationToken ct);
}

/// <summary>
/// Hazırlanmış (önce-durumu kaydedilmiş) değişiklik. <see cref="CommitAsync"/> çağrılmadan dispose edilirse
/// <see cref="ChangeState.NotApplied"/> olarak işaretlenir.
/// </summary>
public interface IPreparedChange : IAsyncDisposable
{
    long EntryId { get; }

    ChangeRecord Record { get; }

    Task CommitAsync(CancellationToken ct);

    Task FailAsync(string errorMessage, CancellationToken ct);
}
