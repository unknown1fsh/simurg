using Microsoft.Extensions.Logging;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Primitives;

namespace SsayCare.Safety.Rollback;

/// <summary>
/// Bir changeset'i ters sırada geri alır. Geri alınamayan adımlar atlanır ve sonuçta sayılır;
/// başarısız adımlar sonraki denemede tekrar denenebilir (<see cref="ChangeState.RollbackFailed"/>).
/// </summary>
public sealed partial class RollbackService(IChangeJournal journal, IChangeReverter reverter, ILogger<RollbackService> logger)
{
    private static readonly ChangeState[] Revertible = [ChangeState.Applied, ChangeState.Verified, ChangeState.Failed, ChangeState.RollbackFailed];

    public async Task<RollbackResult> RollbackAsync(ChangesetId changeset, IProgress<ActionProgress>? progress, CancellationToken ct)
    {
        _ = await journal.GetChangesetAsync(changeset, ct).ConfigureAwait(false)
            ?? throw new JournalException($"Changeset {changeset} does not exist.");

        var entries = (await journal.GetEntriesAsync(changeset, ct).ConfigureAwait(false))
            .Where(e => Revertible.Contains(e.State) && !e.Record.IsInformational)
            .OrderByDescending(e => e.Sequence)
            .ToList();

        int rolledBack = 0, failed = 0, notReversible = 0, done = 0;
        var errors = new List<string>();

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ActionProgress(done++, entries.Count, entry.Record.Target));

            if (entry.Record.Reversibility == Reversibility.Irreversible)
            {
                notReversible++;
                continue;
            }

            try
            {
                await reverter.RevertAsync(entry, ct).ConfigureAwait(false);
                await journal.SetEntryStateAsync(entry.EntryId, ChangeState.RolledBack, null, ct).ConfigureAwait(false);
                rolledBack++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogRevertFailed(logger, entry.EntryId, entry.Record.Target, ex);
                await journal.SetEntryStateAsync(entry.EntryId, ChangeState.RollbackFailed, ex.Message, ct).ConfigureAwait(false);
                errors.Add($"{entry.Record.Target}: {ex.Message}");
                failed++;
            }
        }

        var outcome = failed == 0 && notReversible == 0 ? ChangesetOutcome.RolledBack : ChangesetOutcome.PartiallyRolledBack;
        await journal.CompleteChangesetAsync(changeset, outcome, ct).ConfigureAwait(false);
        progress?.Report(new ActionProgress(entries.Count, entries.Count, null));
        return new RollbackResult(changeset, rolledBack, failed, notReversible, errors);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Rollback of journal entry {EntryId} ({Target}) failed")]
    private static partial void LogRevertFailed(ILogger logger, long entryId, string target, Exception exception);
}
