using SsayCare.Core.Registry;

namespace SsayCare.Modules.Optimization.Services;

/// <param name="Executable">Üçüncü taraf servisin dosyası; katalogdaki Windows servislerinde <c>null</c>.</param>
internal sealed record ServiceTarget(string Name, ServiceStartType Target, string? Executable = null);

/// <summary>
/// Servis profilleri (ADR-0018). Listeler bilinçli olarak kısadır: Windows 11 varsayılanları çoğu servisi zaten
/// tetikleyiciyle başlatır. Bir profil yalnızca servisi "daha az otomatik" yöne taşır; hiçbir servisi açmaz.
/// "Oyun" profili yoktur: oyunda gerçek etkisi olan bir servis kapatma yoktur ve oyuncuların ihtiyaç duyduğu servisler
/// (Xbox, Teredo/IP Helper) bu tür profillerde yanlışlıkla kapatılır. Oyun Modu bu ihtiyacı karşılar.
/// </summary>
internal static class ServiceCatalog
{
    /// <summary>Hiçbir profilde değişmeyen servisler. Eylem bu listeyi çalışma anında da denetler.</summary>
    public static IReadOnlySet<string> Locked { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "DcomLaunch", "RpcEptMapper", "WinDefend", "WdNisSvc", "SecurityHealthService", "mpssvc", "BFE",
        "wuauserv", "UsoSvc", "WaaSMedicSvc", "BITS", "TrustedInstaller", "Winmgmt", "EventLog", "CryptSvc", "Dhcp",
        "Dnscache", "LSM", "SamSs", "ProfSvc", "Schedule", "Power", "PlugPlay", "AudioSrv", "AudioEndpointBuilder",
        "Themes", "ShellHWDetection", "wscsvc", "VaultSvc", "gpsvc",
    };

    /// <summary>Güvenli: kullanılmayan bilinen özellikler ve uzaktan registry erişimi (sertleştirme).</summary>
    public static IReadOnlyList<ServiceTarget> Safe { get; } =
    [
        new("RemoteRegistry", ServiceStartType.Disabled),
        new("RetailDemo", ServiceStartType.Disabled),
        new("MapsBroker", ServiceStartType.Manual),
        new("Fax", ServiceStartType.Manual),
    ];

    /// <summary>Dengeli: Güvenli + isteğe bağlı başlatılabilecek arka plan servisleri (devre dışı değil, El ile).</summary>
    public static IReadOnlyList<ServiceTarget> Balanced { get; } =
    [
        .. Safe,
        new("TrkWks", ServiceStartType.Manual),
        new("WMPNetworkSvc", ServiceStartType.Manual),
        new("WalletService", ServiceStartType.Manual),
        new("stisvc", ServiceStartType.Manual),
    ];

    /// <summary>Başlangıç tiplerinin "otomatiklik" sırası; profil yalnızca daha düşük sıraya taşır.</summary>
    public static int Rank(ServiceStartType type) => type switch
    {
        ServiceStartType.Boot or ServiceStartType.System => 4,
        ServiceStartType.Automatic => 3,
        ServiceStartType.AutomaticDelayed => 2,
        ServiceStartType.Manual => 1,
        _ => 0,
    };
}
