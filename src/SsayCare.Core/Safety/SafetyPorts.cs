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

/// <param name="LatestKnown">Noktalar listelenemediyse (ör. yetkisiz geliştirme Engine'i) false; <paramref name="Latest"/> o zaman "yok" değil "bilinmiyor" demektir.</param>
public sealed record RestorePointStatus(bool ProtectionEnabled, RestorePointInfo? Latest, bool LatestKnown = true);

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
    OriginalLocationMissing,
    VolumeUnavailable,
    IntegrityMismatch,
    Failed,
}

/// <summary>
/// Korunan konumların anlık görünümü (çağıran kullanıcıya göre). Platform katmanı üretir, yol politikası tüketir.
/// Tüm yollar tam nitelikli ve sonunda ayırıcı olmadan verilir.
/// </summary>
/// <param name="DeniedSubtrees">İstisnasız yasak alt ağaçlar (System32, Program Files, kullanıcı belgeleri, OneDrive…).</param>
/// <param name="DeniedExact">Yalnızca kendisi yasak olan yollar (profil kökü, Users klasörü…).</param>
/// <param name="RestrictedRoot">Yalnızca <paramref name="RestrictedRootExceptions"/> altına izin verilen kök (%SystemRoot%).</param>
/// <param name="RestrictedRootExceptions">Kısıtlı kök altında izinli alt ağaçlar.</param>
/// <param name="VolumeRootProtectedNames">Her birim kökünde yasak girdi adları.</param>
public sealed record ProtectedLocations(
    IReadOnlyList<string> DeniedSubtrees,
    IReadOnlyList<string> DeniedExact,
    string RestrictedRoot,
    IReadOnlyList<string> RestrictedRootExceptions,
    IReadOnlyList<string> VolumeRootProtectedNames);

public interface IProtectedLocationsProvider
{
    ProtectedLocations GetFor(Actions.CallerIdentity caller);
}

/// <summary>Karantina planı: journal'a önce bu yazılır (write-ahead), sonra yürütülür.</summary>
public sealed record QuarantinePlan(ChangesetId Changeset, string OriginalPath, string QuarantinePath, long Size);

public sealed record QuarantinePlanResult(QuarantinePlan? Plan, Ports.FileOpResult? Failure);

public sealed record QuarantineResult(Ports.FileOpResult Operation, QuarantineManifest? Manifest);

/// <summary>Silinmek yerine taşınan dosyaların deposu (ADR-0008).</summary>
public interface IQuarantine
{
    QuarantinePlanResult Plan(ChangesetId changeset, string path, Ports.PathAuthorization authorization);

    Task<QuarantineResult> ExecuteAsync(QuarantinePlan plan, Ports.PathAuthorization authorization, CancellationToken ct);

    Task<QuarantineManifest?> FindManifestAsync(string quarantinePath, CancellationToken ct);

    Task<QuarantineRestoreStatus> RestoreAsync(QuarantineManifest manifest, Ports.PathAuthorization destinationAuthorization, CancellationToken ct);

    /// <summary>Süresi dolan öğeleri kalıcı siler; silinenleri döner (journal kaydı için).</summary>
    Task<IReadOnlyList<QuarantineManifest>> PurgeExpiredAsync(CancellationToken ct);
}

/// <summary>
/// Silinecek registry anahtar ağacının yedeği: geri alma için anlık görüntü ve insan okunur <c>.reg</c> (SAFETY.md §2).
/// Dönen yollar changeset klasörüne görelidir ve <c>RegistryKeyDeleted</c> kaydına yazılır.
/// </summary>
public interface IRegistryKeyBackup
{
    Task<(string SnapshotFile, string AuditRegFile)> BackupAsync(ChangesetId changeset, Registry.RegistryKeyPath key, CancellationToken ct);
}

/// <summary>Registry yazma politikası: COM anahtarları ve güvenliği zayıflatabilecek konumlar yazmaya kapalıdır.</summary>
public interface IRegistryWritePolicy
{
    /// <returns><c>null</c> izinliyse; aksi hâlde ret gerekçesi.</returns>
    string? Evaluate(Registry.RegistryKeyPath key, string? valueName);
}
