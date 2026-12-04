using SsayCare.Core.Ports;
using SsayCare.Core.Safety;

namespace SsayCare.Core.Actions;

/// <summary>
/// Çağıranın klasörleri. Engine bunları istemciden almaz; çağıranın token'ından çözer (ADR-0016).
/// </summary>
public sealed record UserFolders(string Profile, string LocalAppData, string RoamingAppData)
{
    /// <summary>VARSAYIM: kullanıcı TEMP'i varsayılan konumdadır (%LOCALAPPDATA%\Temp). Özelleştirilmiş TEMP Faz 2'de okunur.</summary>
    public string Temp => Path.Combine(LocalAppData, "Temp");
}

/// <param name="ProgramFiles">64-bit Program Files; bilinmiyorsa <c>null</c> (yalnızca artık taraması kullanır).</param>
public sealed record SystemFolders(string Windows, string ProgramData, string? ProgramFiles = null, string? ProgramFilesX86 = null);

/// <summary>
/// Bir eylemin çağırana özgü bağımlılıkları. Engine her Analyze için yeni bir ortam ve eylem örneği oluşturur;
/// aynı örnek o analizin Apply'ında kullanılır. Yazma yetenekli bağımlılıklar burada olduğu için
/// <c>AnalyzeAsync</c>'in bunları kullanmadığı <c>ActionContract</c> testleriyle kanıtlanır.
/// </summary>
public sealed record ActionEnvironment(
    CallerIdentity Caller,
    UserFolders User,
    SystemFolders System,
    IReadOnlyFileSystem FileSystem,
    IPathPolicy PathPolicy,
    ISecureFileOps FileOps,
    IQuarantine Quarantine,
    IProcessQuery Processes,
    IClock Clock,
    SystemControls? Controls = null)
{
    /// <summary>Sistem yapılandırması değiştiren eylemler için zorunlu; dosya temizliği kullanmaz.</summary>
    public SystemControls RequiredControls =>
        Controls ?? throw new InvalidOperationException("This action requires system controls; the engine did not provide them.");
}

/// <summary>Kataloğa kayıtlı eylem tanımı. Engine whitelist'i bu sağlayıcıların listesidir.</summary>
public interface IActionProvider
{
    ActionDescriptor Descriptor { get; }

    IMaintenanceAction Create(ActionEnvironment environment);
}
