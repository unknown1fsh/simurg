using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace SsayCare.Ipc.Client;

public enum EngineServerKind
{
    /// <summary>Pipe sunucusu, SCM'de kayıtlı <c>SsayCareEngine</c> servisinin süreci.</summary>
    InstalledService,

    /// <summary>Servis kurulu değil; geliştirme konsolu Engine'i (yalnızca DEBUG istemcilerinde kabul edilir).</summary>
    DevelopmentEngine,

    Untrusted,
}

/// <summary>
/// İstemci tarafı sunucu doğrulaması (pipe squatting'e karşı, ADR-0004). Servis yalnızca yöneticilerce oluşturulabildiği
/// için "pipe sunucusunun PID'i = servisin PID'i" eşleşmesi, sıradan bir sürecin Engine taklidi yapmasını engeller.
/// </summary>
public static partial class EngineServerTrust
{
    public const string ServiceName = "SsayCareEngine";

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const int ScStatusProcessInfo = 0;
    private const int ErrorServiceDoesNotExist = 1060;
    private const uint ServiceRunning = 4;

    public static EngineClient.ServerVerifier Create(bool allowDevelopmentEngine) =>
        pipe => Classify(pipe) switch
        {
            EngineServerKind.InstalledService => true,
            EngineServerKind.DevelopmentEngine => allowDevelopmentEngine,
            _ => false,
        };

    public static EngineServerKind Classify(NamedPipeClientStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverPid))
        {
            return EngineServerKind.Untrusted;
        }

        var servicePid = QueryServiceProcessId(out var installed);
        if (installed)
        {
            // Servis kuruluysa pipe yalnızca onun sürecine ait olabilir; aksi hâlde biri adı ele geçirmiştir.
            return servicePid == serverPid ? EngineServerKind.InstalledService : EngineServerKind.Untrusted;
        }

        return EngineServerKind.DevelopmentEngine;
    }

    /// <returns>Çalışan servisin PID'i; servis yok ya da çalışmıyorsa 0.</returns>
    private static uint QueryServiceProcessId(out bool installed)
    {
        installed = false;
        var manager = OpenSCManagerW(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            var service = OpenServiceW(manager, ServiceName, ServiceQueryStatus);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error == ErrorServiceDoesNotExist)
                {
                    return 0;
                }

                // Servis var ama sorgulanamıyor: güvenli tarafta kal, kurulu say.
                installed = true;
                return 0;
            }

            installed = true;
            try
            {
                var status = default(ServiceStatusProcess);
                var ok = QueryServiceStatusEx(service, ScStatusProcessInfo, ref status, Marshal.SizeOf<ServiceStatusProcess>(), out _);
                return ok && status.CurrentState == ServiceRunning ? status.ProcessId : 0;
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint serverProcessId);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr OpenServiceW(IntPtr manager, string serviceName, uint desiredAccess);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatusEx(IntPtr service, int infoLevel, ref ServiceStatusProcess buffer, int bufferSize, out int bytesNeeded);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(IntPtr handle);
}
