namespace SsayCare.Core.Ports;

/// <summary>Windows Update'in sunduğu güncelleme (WUA <c>IUpdate</c>). Kimlik + revizyon güncellemeyi tam belirler.</summary>
/// <param name="DriverClass">Sürücü sınıfı (Display, Net, ...); sürücü değilse <c>null</c>.</param>
/// <param name="DriverDate">Sürücü paketinin tarihi.</param>
/// <param name="MaxDownloadBytes">İndirme boyutu üst sınırı; bilinmiyorsa <c>null</c>.</param>
public sealed record AvailableUpdate(
    string UpdateId,
    int Revision,
    string Title,
    string? DriverClass,
    string? DriverManufacturer,
    DateTimeOffset? DriverDate,
    long? MaxDownloadBytes,
    bool EulaAccepted);

/// <summary>WUA <c>OperationResultCode</c> ile aynı sıra.</summary>
public enum UpdateOperationResult
{
    NotStarted,
    InProgress,
    Succeeded,
    SucceededWithErrors,
    Failed,
    Aborted,
}

public sealed record UpdateHistoryEntry(string Title, DateTimeOffset Date, UpdateOperationResult Result, int HResult);

/// <param name="HResult">WUA'nın bildirdiği hata kodu; başarıda 0.</param>
public sealed record UpdateInstallResult(string UpdateId, UpdateOperationResult Result, int HResult, bool RebootRequired);

/// <summary>Ekran kartı sürücüsü (<c>Win32_VideoController</c>).</summary>
public sealed record VideoDriver(string Name, string? Manufacturer, string? Version, DateTimeOffset? Date);

/// <summary>
/// Windows Update Agent ile sürücü güncellemesi (ADR-0020 §3b). Yalnızca Microsoft'un Windows Update üzerinden dağıttığı
/// sürücüler; üçüncü taraf sürücü deposu yoktur. Kurulum yalnızca arama sonucundaki kimliklerle yapılır.
/// </summary>
public interface IWindowsUpdateAgent
{
    /// <summary>Kurulmamış, gizlenmemiş sürücü güncellemeleri. Windows Update hizmetine çevrim içi sorar; hiçbir şey değiştirmez.</summary>
    Task<IReadOnlyList<AvailableUpdate>> SearchDriversAsync(CancellationToken ct);

    /// <summary>
    /// Verilen güncellemeyi yeniden arar, indirir ve kurar. Lisans onayı gerektiren güncelleme kurulmaz
    /// (<see cref="UpdateOperationResult.NotStarted"/>): onayı kullanıcı Windows Update ayarlarında verir.
    /// </summary>
    Task<UpdateInstallResult> InstallDriverAsync(string updateId, int revision, IProgress<string>? output, CancellationToken ct);
}

/// <summary>
/// Windows Update durumu (ADR-0020 §3c). Salt okumadır ve ağa çıkmaz: bekleyen güncellemeler WUA'nın yerel önbelleğinden
/// okunur. Okunamayan bilgi <c>null</c> döner.
/// </summary>
public interface IUpdateStatusProbe
{
    /// <summary>Son çevrim içi taramanın bulduğu, kurulmamış yazılım güncellemeleri.</summary>
    IReadOnlyList<AvailableUpdate>? GetPendingUpdates();

    /// <summary>En yeni ilk; en fazla <paramref name="count"/> kayıt.</summary>
    IReadOnlyList<UpdateHistoryEntry>? GetRecentHistory(int count);

    bool? IsRebootPending();

    IReadOnlyList<VideoDriver>? GetVideoDrivers();
}
