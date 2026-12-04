namespace SsayCare.Core.Ports;

/// <summary>Microsoft Defender durumu (<c>MSFT_MpComputerStatus</c>). Okunamayan alan <c>null</c>'dır.</summary>
/// <param name="RunningMode">"Normal", "Passive mode", "EDR Block Mode" vb.; başka bir AV etkinken Defender pasiftir.</param>
public sealed record DefenderStatus(
    bool? AntivirusEnabled,
    bool? RealTimeProtectionEnabled,
    DateTimeOffset? SignatureLastUpdated,
    bool? TamperProtected,
    string? RunningMode);

/// <summary>Windows Güvenlik Merkezi'ne kayıtlı antivirüs ürünü (<c>root\SecurityCenter2</c>).</summary>
public sealed record AntivirusProduct(string Name, bool Enabled, bool UpToDate);

public enum EncryptionProtection
{
    Unknown,
    Off,
    On,
}

public sealed record VolumeEncryption(string Volume, bool IsOsVolume, EncryptionProtection Protection);

/// <param name="SpecVersion">TPM belirtim sürümü, örn. "2.0".</param>
public sealed record TpmStatus(bool Present, bool? Enabled, bool? Activated, string? SpecVersion);

/// <param name="HvciRunning">Bellek Bütünlüğü (Hypervisor-protected Code Integrity) çalışıyor.</param>
public sealed record DeviceGuardStatus(bool VbsRunning, bool HvciRunning);

public enum PortProtocol
{
    Tcp,
    Udp,
}

/// <param name="Address">Dinlenen yerel adres; <c>0.0.0.0</c>/<c>::</c> tüm arabirimler demektir.</param>
public sealed record ListeningPort(PortProtocol Protocol, string Address, int Port, int ProcessId, string? ProcessName)
{
    public bool IsAllInterfaces => Address is "0.0.0.0" or "::";

    public bool IsLoopback => Address is "127.0.0.1" or "::1";
}

/// <summary>
/// Güvenlik durumu sorguları (ADR-0019). Salt okumadır; ağa çıkmaz. Her yöntem bağımsızdır: okunamayan bilgi <c>null</c>
/// döner ve rapor yine üretilir.
/// </summary>
public interface ISecurityProbe
{
    DefenderStatus? GetDefender();

    IReadOnlyList<AntivirusProduct>? GetAntivirusProducts();

    IReadOnlyList<VolumeEncryption>? GetVolumeEncryption();

    TpmStatus? GetTpm();

    DeviceGuardStatus? GetDeviceGuard();

    /// <summary>Yerel Administrators (S-1-5-32-544) grubunun üyeleri, "ETKİ\ad" biçiminde.</summary>
    IReadOnlyList<string>? GetLocalAdministrators();

    IReadOnlyList<ListeningPort>? GetListeningPorts();
}
