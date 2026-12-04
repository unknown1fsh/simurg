using System.Runtime.InteropServices;

namespace SsayCare.Client.GameMode;

/// <summary>Windows güç planları. Etkin plan kullanıcı oturumu ayarıdır; standart kullanıcı değiştirebilir (powercfg /setactive gibi).</summary>
public interface IPowerSchemes
{
    Guid? GetActive();

    bool SetActive(Guid scheme);

    bool Exists(Guid scheme);

    bool IsOnBattery();
}

public static class KnownPowerSchemes
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    /// <summary>Yalnızca kullanıcı ya da OEM tarafından çoğaltılmışsa görünür; yoksa oluşturulmaz.</summary>
    public static readonly Guid UltimatePerformance = new("e9a42b02-d5df-448d-aa00-03f14749eb61");
}

/// <summary>powrprof.dll üzerinden güç planı erişimi.</summary>
public sealed partial class WindowsPowerSchemes : IPowerSchemes
{
    private const uint AccessScheme = 16;
    private const uint ErrorSuccess = 0;

    public unsafe Guid? GetActive()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var pointer) != ErrorSuccess || pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return *(Guid*)pointer;
        }
        finally
        {
            LocalFree(pointer);
        }
    }

    public bool SetActive(Guid scheme) => PowerSetActiveScheme(IntPtr.Zero, in scheme) == ErrorSuccess;

    public unsafe bool Exists(Guid scheme)
    {
        for (uint index = 0; ; index++)
        {
            Guid candidate;
            var size = (uint)sizeof(Guid);
            if (PowerEnumerate(IntPtr.Zero, null, null, AccessScheme, index, (byte*)&candidate, ref size) != ErrorSuccess)
            {
                return false;
            }

            if (candidate == scheme)
            {
                return true;
            }
        }
    }

    public bool IsOnBattery() => GetSystemPowerStatus(out var status) && status.AcLineStatus == 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(IntPtr userRootPowerKey, in Guid schemeGuid);

    [LibraryImport("powrprof.dll")]
    private static unsafe partial uint PowerEnumerate(IntPtr rootPowerKey, Guid* schemeGuid, Guid* subGroupGuid, uint accessFlags, uint index, byte* buffer, ref uint bufferSize);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr memory);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out SystemPowerStatus status);
}
