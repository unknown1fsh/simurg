using SsayCare.Core.Compatibility;
using SsayCare.Core.Registry;

namespace SsayCare.Core.Ports;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public interface IOsInfoProvider
{
    OsInfo GetOsInfo();
}

public sealed record FileSystemEntry(
    string FullPath,
    bool IsDirectory,
    long Length,
    FileAttributes Attributes,
    DateTimeOffset LastWriteTimeUtc,
    DateTimeOffset LastAccessTimeUtc)
{
    // Win32 FILE_ATTRIBUTE_RECALL_ON_OPEN / RECALL_ON_DATA_ACCESS: bulut yer tutucusu (OneDrive Files On-Demand).
    public const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    public const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    public bool IsReparsePoint => Attributes.HasFlag(FileAttributes.ReparsePoint);

    public bool IsCloudPlaceholder => (Attributes & (RecallOnOpen | RecallOnDataAccess)) != 0 || Attributes.HasFlag(FileAttributes.Offline);
}

/// <summary>Yalnızca okuma. Reparse point'ler izlenmez: girdi olarak döner, içine inilmez.</summary>
public interface IReadOnlyFileSystem
{
    FileSystemEntry? GetEntry(string path);

    /// <summary>Tek seviye listeler. Erişilemeyen girdiler atlanır.</summary>
    IEnumerable<FileSystemEntry> EnumerateEntries(string directory);

    /// <summary>Küçük bir yapılandırma dosyasını (ör. profiles.ini) okur. Reparse point, bulut yer tutucusu veya sınırı aşan dosya için <c>null</c>.</summary>
    string? ReadSmallTextFile(string path, int maxBytes);
}

public interface IReadOnlyRegistry
{
    bool KeyExists(RegistryKeyPath key);

    RegistryValue? GetValue(RegistryValuePath path);

    IReadOnlyList<string> GetValueNames(RegistryKeyPath key);

    IReadOnlyList<string> GetSubKeyNames(RegistryKeyPath key);
}

/// <summary>Yazma yetenekli registry. Yalnızca Apply/Rollback yollarında ve Safety katmanında kullanılır.</summary>
public interface IRegistry : IReadOnlyRegistry
{
    void CreateKey(RegistryKeyPath key);

    void SetValue(RegistryValuePath path, RegistryValue value);

    bool DeleteValue(RegistryValuePath path);

    bool DeleteKeyTree(RegistryKeyPath key);
}

public enum FileOpStatus
{
    Success,
    NotFound,
    DeniedByPolicy,
    ReparsePoint,
    CloudPlaceholder,
    Locked,
    AccessDenied,
    DestinationExists,
    Failed,
}

public sealed record FileOpResult(FileOpStatus Status, string Path, int Win32Error = 0, string? Detail = null)
{
    public bool Succeeded => Status == FileOpStatus.Success;
}

/// <summary>Bir dosya işleminin izinli kökleri; işlem anında son yol bununla yeniden doğrulanır (TOCTOU).</summary>
public sealed class PathAuthorization
{
    private readonly Safety.IPathPolicy _policy;

    public PathAuthorization(Safety.IPathPolicy policy, IReadOnlyList<string> allowedRoots)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(allowedRoots);
        if (allowedRoots.Count == 0)
        {
            throw new ArgumentException("At least one allowed root is required.", nameof(allowedRoots));
        }

        _policy = policy;
        AllowedRoots = allowedRoots;
    }

    public IReadOnlyList<string> AllowedRoots { get; }

    public Safety.PathDecision Check(string path) => _policy.Evaluate(path, AllowedRoots);
}

/// <summary>Yıkıcı dosya işlemleri: handle tabanlı, reparse point izlemez (ADR-0007).</summary>
public interface ISecureFileOps
{
    FileOpResult DeleteFile(string path, PathAuthorization authorization);

    /// <summary>Aynı birim içinde taşır (rename). Hedef varsa üzerine yazmaz.</summary>
    FileOpResult MoveFile(string sourcePath, string destinationPath, PathAuthorization sourceAuthorization);

    /// <summary>
    /// Engine'in kendi deposundaki bir dosyayı (karantina) doğrulanmış hedef dizine taşır. Hedef dizin handle olarak açılır,
    /// reparse point değilse ve gerçek yolu politikadan geçerse dosya bu handle'a göre göreli adla taşınır.
    /// Kaynak politika denetiminden geçmez: yalnızca Engine'in kendi oluşturduğu yollar verilmelidir.
    /// </summary>
    FileOpResult MoveOwnedFileInto(string ownedSourcePath, string destinationDirectory, string fileName, PathAuthorization destinationAuthorization);

    /// <summary>Boş dizini siler.</summary>
    FileOpResult DeleteEmptyDirectory(string path, PathAuthorization authorization);
}

/// <summary>Servis başlangıç tipi. Değişiklikler yalnızca SCM API ile yapılır (registry ile değil).</summary>
public interface IServiceManager
{
    /// <summary>Servis yoksa <c>null</c>.</summary>
    ServiceInfo? Describe(string serviceName);

    Registry.ServiceStartType? GetStartType(string serviceName);

    void SetStartType(string serviceName, Registry.ServiceStartType startType);
}

/// <param name="Path">Görevin tam yolu (<c>\Klasör\Ad</c>).</param>
/// <param name="Command">İlk çalıştırma eyleminin komutu; yoksa <c>null</c>.</param>
public sealed record StartupTask(string Path, bool Enabled, string? Command);

/// <summary>Zamanlanmış görev durumu; görev oluşturulmaz ve silinmez.</summary>
public interface IScheduledTaskManager
{
    bool? IsEnabled(string taskPath);

    void SetEnabled(string taskPath, bool enabled);

    /// <summary>Açılışta ya da oturum açarken tetiklenen görevler. Salt okuma.</summary>
    IReadOnlyList<StartupTask> ListStartupTasks();
}
