namespace SsayCare.Core.Exceptions;

/// <summary>
/// Tüm domain hatalarının tabanı. <see cref="ErrorCode"/> kararlıdır; IPC sınırında kullanıcı diline çevrilen
/// kaynak anahtarına eşlenir.
/// </summary>
public abstract class SsayCareException : Exception
{
    protected SsayCareException(string errorCode, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

public sealed class InvalidActionDescriptorException(string message)
    : SsayCareException("action.descriptor-invalid", message);

public sealed class InvalidFindingException(string message)
    : SsayCareException("finding.invalid", message);

public sealed class InvalidApplyPlanException(string message)
    : SsayCareException("apply.plan-invalid", message);

public sealed class PathDeniedException(string path, string reason)
    : SsayCareException("path.denied", $"Path '{path}' denied: {reason}.")
{
    public string Path { get; } = path;

    public string Reason { get; } = reason;
}

public sealed class RegistryPolicyException(string key, string reason)
    : SsayCareException("registry.denied", $"Registry key '{key}' denied: {reason}.")
{
    public string Key { get; } = key;
}

public sealed class JournalException(string message, Exception? inner = null)
    : SsayCareException("journal.error", message, inner);

public sealed class IllegalStateTransitionException(string from, string to)
    : SsayCareException("journal.illegal-transition", $"Illegal change state transition {from} -> {to}.");

public sealed class ActionNotFoundException(string actionId)
    : SsayCareException("action.not-found", $"Unknown action '{actionId}'.");

public sealed class UnauthorizedActionException(string actionId, string reason)
    : SsayCareException("action.unauthorized", $"Caller is not authorized for '{actionId}': {reason}.");

/// <summary>İstemcinin gönderdiği bir seçenek (ör. analiz ipucu) doğrulamadan geçmedi.</summary>
public sealed class InvalidCommandOptionException(string option, string reason)
    : SsayCareException("command.option-invalid", $"Option '{option}' rejected: {reason}.");

public sealed class AnalysisExpiredException(string analysisId)
    : SsayCareException("analysis.expired", $"Analysis '{analysisId}' is expired or unknown.");

public sealed class QuarantineException(string message, Exception? inner = null)
    : SsayCareException("quarantine.error", message, inner);

public sealed class RestorePointRequiredException(DateTimeOffset? latestRestorePoint)
    : SsayCareException("restore-point.skipped", $"Windows did not create a new restore point (frequency limit). Latest: {latestRestorePoint:O}.")
{
    public DateTimeOffset? LatestRestorePoint { get; } = latestRestorePoint;
}

public sealed class RestorePointException(string message, Exception? inner = null)
    : SsayCareException("restore-point.error", message, inner);
