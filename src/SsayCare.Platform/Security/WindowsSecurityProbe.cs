using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using SsayCare.Core.Ports;

namespace SsayCare.Platform.Security;

/// <summary>
/// Güvenlik durumu sorguları (ADR-0019): WMI, iphlpapi ve netapi32. Salt okumadır. Her sorgu kendi hatasını yutar ve
/// <c>null</c> döner (erişim reddi, sınıf yok, servis kapalı); bir bilginin okunamaması raporu durdurmaz.
/// </summary>
public sealed partial class WindowsSecurityProbe : ISecurityProbe
{
    public DefenderStatus? GetDefender() =>
        Try(() =>
        {
            foreach (var status in Query(@"root\Microsoft\Windows\Defender", "SELECT AntivirusEnabled, RealTimeProtectionEnabled, AntivirusSignatureLastUpdated, IsTamperProtected, AMRunningMode FROM MSFT_MpComputerStatus"))
            {
                using (status)
                {
                    return new DefenderStatus(
                        status["AntivirusEnabled"] as bool?,
                        status["RealTimeProtectionEnabled"] as bool?,
                        status["AntivirusSignatureLastUpdated"] is string updated ? new DateTimeOffset(ManagementDateTimeConverter.ToDateTime(updated)) : null,
                        status["IsTamperProtected"] as bool?,
                        status["AMRunningMode"] as string);
                }
            }

            return null;
        });

    /// <summary>
    /// <c>productState</c> belgelenmemiştir. VARSAYIM (yaygın çözümleme): ikinci bayt 0x10/0x11 = etkin, son bayt 0x00 = güncel.
    /// DOĞRULA: üçüncü taraf AV kurulu Sandbox'ta.
    /// </summary>
    public IReadOnlyList<AntivirusProduct>? GetAntivirusProducts() =>
        Try(() =>
        {
            var products = new List<AntivirusProduct>();
            foreach (var product in Query(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"))
            {
                using (product)
                {
                    if (product["displayName"] is string name && product["productState"] is uint state)
                    {
                        var activity = (state >> 8) & 0xFF;
                        products.Add(new AntivirusProduct(name, activity is 0x10 or 0x11, (state & 0xFF) == 0));
                    }
                }
            }

            // SecurityCenter2 aynı ürünü birden çok kez kaydedebilir (yeniden kurulum, sürüm geçişi): en iyi durumdaki kayıt
            // ürünün gerçek durumudur, eski kayıtlar sahte "kapalı" uyarısı üretmemeli.
            return (IReadOnlyList<AntivirusProduct>)products
                .GroupBy(static p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(static g => g.OrderByDescending(static p => p.Enabled).ThenByDescending(static p => p.UpToDate).First())
                .ToList();
        });

    /// <summary>Yönetici yetkisi gerektirir (Engine SYSTEM olarak çalışır); aksi hâlde <c>null</c>.</summary>
    public IReadOnlyList<VolumeEncryption>? GetVolumeEncryption() =>
        Try(() =>
        {
            var volumes = new List<VolumeEncryption>();
            foreach (var volume in Query(@"root\CIMV2\Security\MicrosoftVolumeEncryption", "SELECT DriveLetter, ProtectionStatus, VolumeType FROM Win32_EncryptableVolume"))
            {
                using (volume)
                {
                    if (volume["DriveLetter"] is not string letter || letter.Length == 0)
                    {
                        continue;
                    }

                    var protection = volume["ProtectionStatus"] switch
                    {
                        (uint)0 => EncryptionProtection.Off,
                        (uint)1 => EncryptionProtection.On,
                        _ => EncryptionProtection.Unknown,
                    };
                    volumes.Add(new VolumeEncryption(letter, volume["VolumeType"] is (uint)0, protection));
                }
            }

            return (IReadOnlyList<VolumeEncryption>)volumes.OrderBy(static v => v.Volume, StringComparer.OrdinalIgnoreCase).ToList();
        });

    public TpmStatus? GetTpm() =>
        Try(() =>
        {
            foreach (var tpm in Query(@"root\CIMV2\Security\MicrosoftTpm", "SELECT IsEnabled_InitialValue, IsActivated_InitialValue, SpecVersion FROM Win32_Tpm"))
            {
                using (tpm)
                {
                    var spec = (tpm["SpecVersion"] as string)?.Split(',')[0].Trim();
                    return new TpmStatus(true, tpm["IsEnabled_InitialValue"] as bool?, tpm["IsActivated_InitialValue"] as bool?, spec);
                }
            }

            return new TpmStatus(false, null, null, null);
        });

    public DeviceGuardStatus? GetDeviceGuard() =>
        Try(() =>
        {
            foreach (var guard in Query(@"root\Microsoft\Windows\DeviceGuard", "SELECT VirtualizationBasedSecurityStatus, SecurityServicesRunning FROM Win32_DeviceGuard"))
            {
                using (guard)
                {
                    var running = guard["SecurityServicesRunning"] as uint[] ?? [];
                    return new DeviceGuardStatus(guard["VirtualizationBasedSecurityStatus"] is (uint)2, running.Contains(2u));
                }
            }

            return null;
        });

    public IReadOnlyList<string>? GetLocalAdministrators() =>
        Try(() =>
        {
            // Grup adı yerelleştirilmiştir ("Administrators", "Yöneticiler"); SID'den çözülür.
            var account = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Translate(typeof(NTAccount)).Value;
            var group = account[(account.IndexOf('\\', StringComparison.Ordinal) + 1)..];
            var status = NetLocalGroupGetMembers(null, group, 3, out var buffer, uint.MaxValue, out var read, out _, 0);
            try
            {
                if (status != 0)
                {
                    return null;
                }

                var members = new List<string>((int)read);
                for (var i = 0; i < read; i++)
                {
                    // LOCALGROUP_MEMBERS_INFO_3 yalnızca bir LPWSTR içerir.
                    if (Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, i * IntPtr.Size)) is { Length: > 0 } member)
                    {
                        members.Add(member);
                    }
                }

                return (IReadOnlyList<string>)members.Order(StringComparer.OrdinalIgnoreCase).ToList();
            }
            finally
            {
                if (buffer != 0)
                {
                    _ = NetApiBufferFree(buffer);
                }
            }
        });

    public IReadOnlyList<ListeningPort>? GetListeningPorts() =>
        Try(() =>
        {
            var ports = new List<ListeningPort>();
            ports.AddRange(ReadTable(PortProtocol.Tcp, AfInet, 24, static (row) => (new IPAddress((uint)Marshal.ReadInt32(row, 4)), Port(row, 8), Marshal.ReadInt32(row, 20))));
            ports.AddRange(ReadTable(PortProtocol.Tcp, AfInet6, 56, static (row) => (V6(row, 0), Port(row, 20), Marshal.ReadInt32(row, 52))));
            ports.AddRange(ReadTable(PortProtocol.Udp, AfInet, 12, static (row) => (new IPAddress((uint)Marshal.ReadInt32(row, 0)), Port(row, 4), Marshal.ReadInt32(row, 8))));
            ports.AddRange(ReadTable(PortProtocol.Udp, AfInet6, 28, static (row) => (V6(row, 0), Port(row, 20), Marshal.ReadInt32(row, 24))));
            return (IReadOnlyList<ListeningPort>)ports
                .DistinctBy(static p => (p.Protocol, p.Address, p.Port, p.ProcessId))
                .OrderBy(static p => p.Protocol).ThenBy(static p => p.Port).ThenBy(static p => p.Address, StringComparer.Ordinal)
                .ToList();
        });

    private const int AfInet = 2;
    private const int AfInet6 = 23;
    private const int TcpTableOwnerPidListener = 3;
    private const int UdpTableOwnerPid = 1;

    private static List<ListeningPort> ReadTable(PortProtocol protocol, int family, int rowSize, Func<nint, (IPAddress Address, int Port, int Pid)> parse)
    {
        var tableClass = protocol == PortProtocol.Tcp ? TcpTableOwnerPidListener : UdpTableOwnerPid;
        var size = 0;
        var buffer = nint.Zero;
        try
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var status = protocol == PortProtocol.Tcp
                    ? GetExtendedTcpTable(buffer, ref size, false, family, tableClass, 0)
                    : GetExtendedUdpTable(buffer, ref size, false, family, tableClass, 0);
                if (status == 0)
                {
                    break;
                }

                if (status != 122)
                {
                    // ERROR_INSUFFICIENT_BUFFER dışındaki hatalar (ör. IPv6 kapalı) boş tablo demektir.
                    return [];
                }

                Marshal.FreeHGlobal(buffer);
                buffer = Marshal.AllocHGlobal(size);
            }

            if (buffer == 0)
            {
                return [];
            }

            var count = Marshal.ReadInt32(buffer);
            var names = new Dictionary<int, string?>();
            var result = new List<ListeningPort>(count);
            for (var i = 0; i < count; i++)
            {
                var (address, port, pid) = parse(buffer + 4 + (i * rowSize));
                if (!names.TryGetValue(pid, out var name))
                {
                    names[pid] = name = ProcessName(pid);
                }

                result.Add(new ListeningPort(protocol, address.ToString(), port, pid, name));
            }

            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Port ağ bayt sırasında, DWORD'un alt 16 bitindedir.</summary>
    private static int Port(nint row, int offset)
    {
        var raw = Marshal.ReadInt32(row, offset);
        return ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);
    }

    private static IPAddress V6(nint row, int offset)
    {
        var bytes = new byte[16];
        Marshal.Copy(row + offset, bytes, 0, 16);
        return new IPAddress(bytes);
    }

    private static string? ProcessName(int pid)
    {
        switch (pid)
        {
            case 0:
                return "Idle";
            case 4:
                return "System";
        }

        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Hatalar çağırana iletilir: "sınıf yok" ile "boş sonuç" farklı anlamlar taşır (bilinmiyor / yok).</summary>
    private static List<ManagementObject> Query(string scope, string query)
    {
        using var searcher = new ManagementObjectSearcher(scope, query);
        using var results = searcher.Get();
        return results.Cast<ManagementObject>().ToList();
    }

    private static T? Try<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException or IdentityNotMappedException or InvalidCastException or FormatException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(nint table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int tableClass, uint reserved);

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedUdpTable(nint table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int tableClass, uint reserved);

    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint NetLocalGroupGetMembers(string? server, string group, uint level, out nint buffer, uint preferredMaximum, out uint read, out uint total, nint resume);

    [LibraryImport("netapi32.dll")]
    private static partial uint NetApiBufferFree(nint buffer);
}
