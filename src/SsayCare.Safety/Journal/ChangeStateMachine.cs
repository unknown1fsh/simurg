using SsayCare.Core.Changes;
using SsayCare.Core.Exceptions;

namespace SsayCare.Safety.Journal;

internal static class ChangeStateMachine
{
    private static readonly Dictionary<ChangeState, ChangeState[]> Allowed = new()
    {
        [ChangeState.Prepared] = [ChangeState.Applied, ChangeState.NotApplied, ChangeState.Failed],
        [ChangeState.Applied] = [ChangeState.Verified, ChangeState.RolledBack, ChangeState.RollbackFailed],
        [ChangeState.Verified] = [ChangeState.RolledBack, ChangeState.RollbackFailed],

        // Yarım kalmış bir değişiklik geri alınmaya çalışılabilir.
        [ChangeState.Failed] = [ChangeState.RolledBack, ChangeState.RollbackFailed],
        [ChangeState.RollbackFailed] = [ChangeState.RolledBack, ChangeState.RollbackFailed],
        [ChangeState.NotApplied] = [],
        [ChangeState.RolledBack] = [],
    };

    public static void EnsureAllowed(ChangeState from, ChangeState to)
    {
        if (!Allowed[from].Contains(to))
        {
            throw new IllegalStateTransitionException(from.ToString(), to.ToString());
        }
    }

    public static void EnsureOutcomeAllowed(ChangesetOutcome? current, ChangesetOutcome next)
    {
        if (current is null)
        {
            return;
        }

        // Tamamlanmış bir changeset yalnızca sonradan geri alınabilir.
        if (next is not (ChangesetOutcome.RolledBack or ChangesetOutcome.PartiallyRolledBack))
        {
            throw new IllegalStateTransitionException(current.Value.ToString(), next.ToString());
        }
    }
}
