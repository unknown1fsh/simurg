using SsayCare.Core.Primitives;

namespace SsayCare.Core.Safety;

public enum PathDenialReason
{
    None,
    InvalidPath,
    AlternateDataStream,
    DevicePath,
    OutsideAllowedRoots,
    DenyListed,
    NetworkPath,
}

public sealed record PathDecision(bool Allowed, PathDenialReason Reason, string CanonicalPath, string? Detail = null)
{
    public static PathDecision Allow(string canonicalPath) => new(true, PathDenialReason.None, canonicalPath);

    public static PathDecision Deny(PathDenialReason reason, string path, string? detail = null) => new(false, reason, path, detail);
}

/// <summary>Yol kanonikleştirme + izinli kök + sabit deny-list kontrolü.</summary>
public interface IPathPolicy
{
    PathDecision Evaluate(string path, IReadOnlyList<string> allowedRoots);
}

public sealed record RestorePointInfo(long SequenceNumber, string Description, DateTimeOffset CreatedAt);

public sealed record RestorePointStatus(bool ProtectionEnabled, RestorePointInfo? Latest);

public enum RestorePointOutcome
{
    Created,

    /// <summary>Windows sıklık sınırı (varsayılan 24 saat) nedeniyle yeni nokta oluşmadı.</summary>
    SkippedFrequencyLimit,
    ProtectionDisabled,
    Failed,
}

public sealed record RestorePointResult(RestorePointOutcome Outcome, RestorePointInfo? Point, string? Error = null);

public interface IRestorePointService
{
    Task<RestorePointStatus> GetStatusAsync(CancellationToken ct);

    Task<RestorePointResult> CreateAsync(string description, CancellationToken ct);
}

public sealed record QuarantineManifest(
    ChangesetId Changeset,
    string OriginalPath,
    string QuarantinePath,
    long Size,
    string Sha256,
    FileAttributes Attributes,
    DateTimeOffset CreationTimeUtc,
    DateTimeOffset LastWriteTimeUtc,
    string? OwnerSid,
    DateTimeOffset QuarantinedAt);

public enum QuarantineRestoreStatus
{
    Restored,
    OriginalPathOccupied,
    ItemMissing,
    VolumeUnavailable,
    IntegrityMismatch,
    Failed,
}
