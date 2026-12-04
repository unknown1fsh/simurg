using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Safety;
using SsayCare.Core.Serialization;

namespace SsayCare.Safety.Quarantine;

/// <param name="SystemRoot">Sistem birimindeki karantina kökü (<c>%ProgramData%\SsayCare\Quarantine</c>).</param>
/// <param name="VolumeFolderName">Diğer birimlerde kök klasör adı (ADR-0008).</param>
/// <param name="ApplyAccessControl">Kök klasörlere SYSTEM+Administrators ACL'i uygula (Engine'de true; birim testlerinde false).</param>
public sealed record QuarantineOptions(string SystemRoot, string VolumeFolderName, TimeSpan TimeToLive, bool ApplyAccessControl);

/// <summary>
/// Karantina deposu. Taşıma her zaman aynı birim içinde rename'dir (ACL, zaman damgası, ADS korunur).
/// Bütünlük özeti, dosya Engine'in ACL'li deposuna girdikten sonra hesaplanır.
/// </summary>
public sealed class QuarantineStore(ISecureFileOps fileOps, QuarantineOptions options, IClock clock) : IQuarantine
{
    private const string PayloadExtension = ".bin";
    private const string ManifestExtension = ".json";

    public QuarantinePlanResult Plan(ChangesetId changeset, string path, PathAuthorization authorization)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        var decision = authorization.Check(path);
        if (!decision.Allowed)
        {
            return new QuarantinePlanResult(null, new FileOpResult(FileOpStatus.DeniedByPolicy, path, Detail: decision.Reason.ToString()));
        }

        var info = new FileInfo(decision.CanonicalPath);
        if (!info.Exists)
        {
            return new QuarantinePlanResult(null, new FileOpResult(FileOpStatus.NotFound, decision.CanonicalPath));
        }

        var root = ResolveRoot(decision.CanonicalPath);
        var destination = Path.Combine(root, changeset.ToString(), Guid.NewGuid().ToString("N") + PayloadExtension);
        return new QuarantinePlanResult(new QuarantinePlan(changeset, decision.CanonicalPath, destination, info.Length), null);
    }

    public async Task<QuarantineResult> ExecuteAsync(QuarantinePlan plan, PathAuthorization authorization, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(authorization);
        EnsureStoreDirectory(Path.GetDirectoryName(plan.QuarantinePath)!);

        var before = new FileInfo(plan.OriginalPath);
        var attributes = before.Exists ? before.Attributes : FileAttributes.Normal;
        var created = before.Exists ? before.CreationTimeUtc : default;
        var written = before.Exists ? before.LastWriteTimeUtc : default;
        var owner = TryGetOwner(before);

        var move = fileOps.MoveFile(plan.OriginalPath, plan.QuarantinePath, authorization);
        if (!move.Succeeded)
        {
            return new QuarantineResult(move, null);
        }

        var moved = new FileInfo(plan.QuarantinePath);
        var manifest = new QuarantineManifest(
            plan.Changeset,
            plan.OriginalPath,
            plan.QuarantinePath,
            moved.Length,
            await HashAsync(plan.QuarantinePath, ct).ConfigureAwait(false),
            attributes,
            new DateTimeOffset(created, TimeSpan.Zero),
            new DateTimeOffset(written, TimeSpan.Zero),
            owner,
            clock.UtcNow);

        await WriteManifestAsync(manifest, ct).ConfigureAwait(false);
        return new QuarantineResult(move, manifest);
    }

    public async Task<QuarantineManifest?> FindManifestAsync(string quarantinePath, CancellationToken ct)
    {
        var manifestPath = ManifestPathFor(quarantinePath);
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        await using var stream = File.OpenRead(manifestPath);
        return await JsonSerializer.DeserializeAsync(stream, CoreJsonContext.Default.QuarantineManifest, ct).ConfigureAwait(false);
    }

    public async Task<QuarantineRestoreStatus> RestoreAsync(QuarantineManifest manifest, PathAuthorization destinationAuthorization, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(destinationAuthorization);

        if (!File.Exists(manifest.QuarantinePath))
        {
            var volume = Path.GetPathRoot(manifest.QuarantinePath);
            return volume is not null && !Directory.Exists(volume) ? QuarantineRestoreStatus.VolumeUnavailable : QuarantineRestoreStatus.ItemMissing;
        }

        if (File.Exists(manifest.OriginalPath) || Directory.Exists(manifest.OriginalPath))
        {
            // Kullanıcının sonradan oluşturduğu dosyanın üzerine asla yazılmaz.
            return QuarantineRestoreStatus.OriginalPathOccupied;
        }

        var parent = Path.GetDirectoryName(manifest.OriginalPath)!;
        if (!Directory.Exists(parent))
        {
            return QuarantineRestoreStatus.OriginalLocationMissing;
        }

        if (!string.Equals(await HashAsync(manifest.QuarantinePath, ct).ConfigureAwait(false), manifest.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return QuarantineRestoreStatus.IntegrityMismatch;
        }

        var result = fileOps.MoveOwnedFileInto(manifest.QuarantinePath, parent, Path.GetFileName(manifest.OriginalPath), destinationAuthorization);
        if (!result.Succeeded)
        {
            return result.Status == FileOpStatus.DestinationExists ? QuarantineRestoreStatus.OriginalPathOccupied : QuarantineRestoreStatus.Failed;
        }

        File.Delete(ManifestPathFor(manifest.QuarantinePath));
        TryRemoveEmptyDirectory(Path.GetDirectoryName(manifest.QuarantinePath)!);
        return QuarantineRestoreStatus.Restored;
    }

    public async Task<IReadOnlyList<QuarantineManifest>> PurgeExpiredAsync(CancellationToken ct)
    {
        var purged = new List<QuarantineManifest>();
        foreach (var root in EnumerateRoots())
        {
            foreach (var changesetDir in SafeEnumerateDirectories(root))
            {
                foreach (var manifestFile in Directory.EnumerateFiles(changesetDir, "*" + ManifestExtension))
                {
                    ct.ThrowIfCancellationRequested();
                    QuarantineManifest? manifest;
                    await using (var stream = File.OpenRead(manifestFile))
                    {
                        manifest = await JsonSerializer.DeserializeAsync(stream, CoreJsonContext.Default.QuarantineManifest, ct).ConfigureAwait(false);
                    }

                    if (manifest is null || manifest.QuarantinedAt + options.TimeToLive > clock.UtcNow)
                    {
                        continue;
                    }

                    DeleteOwnedFile(manifest.QuarantinePath);
                    DeleteOwnedFile(manifestFile);
                    purged.Add(manifest);
                }

                TryRemoveEmptyDirectory(changesetDir);
            }
        }

        return purged;
    }

    private string ResolveRoot(string canonicalPath)
    {
        var volume = Path.GetPathRoot(canonicalPath)!;
        var systemVolume = Path.GetPathRoot(Path.GetFullPath(options.SystemRoot))!;
        return string.Equals(volume, systemVolume, StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(options.SystemRoot)
            : Path.Combine(volume, options.VolumeFolderName);
    }

    private IEnumerable<string> EnumerateRoots()
    {
        yield return Path.GetFullPath(options.SystemRoot);
        foreach (var drive in DriveInfo.GetDrives().Where(static d => d is { IsReady: true, DriveType: DriveType.Fixed or DriveType.Removable }))
        {
            yield return Path.Combine(drive.RootDirectory.FullName, options.VolumeFolderName);
        }
    }

    private static List<string> SafeEnumerateDirectories(string root)
    {
        if (!Directory.Exists(root) || new DirectoryInfo(root).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return [];
        }

        return new DirectoryInfo(root).EnumerateDirectories()
            .Where(static d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(static d => d.FullName)
            .ToList();
    }

    private void EnsureStoreDirectory(string changesetDirectory)
    {
        var root = Path.GetDirectoryName(changesetDirectory)!;
        if (!Directory.Exists(root))
        {
            if (options.ApplyAccessControl)
            {
                new DirectoryInfo(root).Create(CreateStoreSecurity());
                if (!string.Equals(root, Path.GetFullPath(options.SystemRoot), StringComparison.OrdinalIgnoreCase))
                {
                    File.SetAttributes(root, FileAttributes.Hidden | FileAttributes.System | FileAttributes.Directory);
                }
            }
            else
            {
                Directory.CreateDirectory(root);
            }
        }

        if (new DirectoryInfo(root).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new Core.Exceptions.QuarantineException($"Quarantine root '{root}' is a reparse point.");
        }

        Directory.CreateDirectory(changesetDirectory);
    }

    private static DirectorySecurity CreateStoreSecurity()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
        {
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(sid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        return security;
    }

    private static async Task WriteManifestAsync(QuarantineManifest manifest, CancellationToken ct)
    {
        var path = ManifestPathFor(manifest.QuarantinePath);
        var temp = path + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            await JsonSerializer.SerializeAsync(stream, manifest, CoreJsonContext.Default.QuarantineManifest, ct).ConfigureAwait(false);
        }

        File.Move(temp, path, overwrite: false);
    }

    private static string ManifestPathFor(string quarantinePath) => Path.ChangeExtension(quarantinePath, ManifestExtension);

    private static async Task<string> HashAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan | FileOptions.Asynchronous);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
    }

    private static string? TryGetOwner(FileInfo file)
    {
        try
        {
            return file.Exists ? file.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier))?.Value : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PrivilegeNotHeldException)
        {
            return null;
        }
    }

    private static void DeleteOwnedFile(string path)
    {
        var info = new FileInfo(path);
        if (info.Exists && !info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            info.Attributes = FileAttributes.Normal;
            info.Delete();
        }
    }

    private static void TryRemoveEmptyDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch (IOException)
        {
            // Eşzamanlı kullanım: bir sonraki temizlikte silinir.
        }
    }
}
