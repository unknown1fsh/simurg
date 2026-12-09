using SsayCare.Core.Registry;
using SsayCare.Core.Safety;

namespace SsayCare.Core.Ports;

public enum SignatureState
{
    Valid,
    NotSigned,
    Invalid,
    FileNotFound,
}

/// <summary>Gömülü Authenticode doğrulaması. Salt okuma; ağa çıkmaz (iptal kontrolü yalnızca yerel önbellek).</summary>
public interface ISignatureVerifier
{
    SignatureState Verify(string filePath);
}

/// <param name="ActiveDependents">Bu servise bağımlı ve devre dışı olmayan servislerin adları.</param>
public sealed record ServiceInfo(string Name, string DisplayName, ServiceStartType StartType, bool IsRunning, IReadOnlyList<string> ActiveDependents);

public enum MediaKind
{
    Unknown,
    Hdd,
    Ssd,
}

/// <param name="HealthStatus">MSFT_PhysicalDisk.HealthStatus metni (Healthy/Warning/Unhealthy) ya da bilinmiyorsa <c>null</c>.</param>
/// <param name="TemperatureCelsius">Ölçülmüş sıcaklık; sürücü bildirmiyorsa <c>null</c>.</param>
/// <param name="WearPercent">SSD aşınma yüzdesi; bildirilmiyorsa <c>null</c>.</param>
public sealed record VolumeHealth(
    char DriveLetter,
    MediaKind Media,
    string? DiskName,
    string? HealthStatus,
    int? TemperatureCelsius,
    int? WearPercent,
    long? ReadErrorsTotal,
    long SizeBytes);

/// <summary>Sabit birimlerin medya tipi ve sağlığı. Salt okuma.</summary>
public interface IStorageInfo
{
    IReadOnlyList<VolumeHealth> GetFixedVolumes();
}

public sealed record ToolRunResult(int ExitCode, string Output)
{
    public bool Succeeded => ExitCode == 0;
}

/// <summary>
/// Windows'un kendi bakım araçları. Kapalı yüzey: her işlem tipli bir yöntemdir; serbest komut satırı yoktur (ADR-0018).
/// </summary>
public interface ISystemTools
{
    /// <summary><c>defrag.exe X: /O</c> — Windows medya tipine göre birleştirme (HDD) ya da ReTrim (SSD) seçer.</summary>
    Task<ToolRunResult> OptimizeVolumeAsync(char driveLetter, CancellationToken ct);
}

/// <summary>
/// Sistem yapılandırmasını değiştiren eylemlerin yazma yetenekli bağımlılıkları (ADR-0018). Analiz bunları değil,
/// <c>AnalysisContext</c>'in salt okuma görünümünü kullanır; imza, servis ve depolama sorguları salt okumadır.
/// </summary>
public sealed record SystemControls(
    IRegistry Registry,
    IRegistryWritePolicy RegistryPolicy,
    IServiceManager Services,
    ISignatureVerifier Signatures,
    IStorageInfo Storage,
    ISystemTools Tools,
    IRepairTools? Repair = null,
    IWindowsUpdateAgent? Updates = null,
    IRegistryKeyBackup? KeyBackup = null,
    IScheduledTaskManager? Tasks = null)
{
    /// <summary>Zamanlanmış görev eylemi için zorunlu.</summary>
    public IScheduledTaskManager RequiredTasks =>
        Tasks ?? throw new InvalidOperationException("This action requires the task scheduler; the engine did not provide it.");

    /// <summary>Registry anahtarı silen eylemler için zorunlu.</summary>
    public IRegistryKeyBackup RequiredKeyBackup =>
        KeyBackup ?? throw new InvalidOperationException("This action requires registry key backup; the engine did not provide it.");

    /// <summary>Sürücü güncelleme eylemi için zorunlu.</summary>
    public IWindowsUpdateAgent RequiredUpdates =>
        Updates ?? throw new InvalidOperationException("This action requires the Windows Update agent; the engine did not provide it.");

    /// <summary>Onarım eylemleri için zorunlu.</summary>
    public IRepairTools RequiredRepair =>
        Repair ?? throw new InvalidOperationException("This action requires repair tools; the engine did not provide them.");
}
