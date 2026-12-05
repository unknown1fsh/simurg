using System.Runtime.InteropServices;

namespace SsayCare.Client.Tools;

public enum LockingAppType
{
    Unknown = 0,
    MainWindow = 1,
    OtherWindow = 2,
    Service = 3,
    Explorer = 4,
    Console = 5,
    Critical = 1000,
}

/// <param name="Service">Kilit bir servisteyse kısa adı.</param>
public sealed record LockingProcess(int ProcessId, string Name, string? Service, LockingAppType Type);

/// <summary>
/// Dosya kilit bulucu (CLAUDE.md §6.9, ADR-0021 §9): Windows Restart Manager'a dosyayı kimin kullandığını sorar.
/// Yalnızca gösterir. Handle zorla kapatılmaz (veri bozar); süreç de öldürülmez, kullanıcıya düzgün kapatması önerilir.
/// </summary>
public static partial class LockFinder
{
    public const int MaxFiles = 64;

    private const int ErrorMoreData = 234;
    private const int SessionKeyLength = 32;

    public static unsafe IReadOnlyList<LockingProcess> Find(IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count is 0 or > MaxFiles || files.Any(static f => !Path.IsPathFullyQualified(f)))
        {
            throw new ArgumentException($"1-{MaxFiles} absolute file paths are required.", nameof(files));
        }

        var key = stackalloc char[SessionKeyLength + 1];
        Check(RmStartSession(out var session, 0, key));
        try
        {
            Check(RmRegisterResources(session, (uint)files.Count, [.. files], 0, 0, 0, 0));
            return List(session);
        }
        finally
        {
            _ = RmEndSession(session);
        }
    }

    private static unsafe List<LockingProcess> List(uint session)
    {
        uint count = 0;
        var result = RmGetList(session, out var needed, ref count, null, out _);
        if (result == 0 || needed == 0)
        {
            return [];
        }

        if (result != ErrorMoreData)
        {
            Check(result);
        }

        // Süreç listesi iki çağrı arasında büyüyebilir: birkaç deneme payı.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            count = needed + 4;
            var buffer = new RmProcessInfo[count];
            fixed (RmProcessInfo* pointer = buffer)
            {
                result = RmGetList(session, out needed, ref count, pointer, out _);
            }

            if (result == 0)
            {
                return [.. buffer.Take((int)count).Select(ToProcess)];
            }

            if (result != ErrorMoreData)
            {
                Check(result);
            }
        }

        throw new IOException("The list of processes using the file kept changing.");
    }

    private static unsafe LockingProcess ToProcess(RmProcessInfo info)
    {
        var name = new string(info.AppName).TrimEnd('\0');
        var service = new string(info.ServiceShortName).TrimEnd('\0');
        var type = Enum.IsDefined((LockingAppType)info.ApplicationType) ? (LockingAppType)info.ApplicationType : LockingAppType.Unknown;
        return new LockingProcess(info.ProcessId, name, service.Length == 0 ? null : service, type);
    }

    private static void Check(int error)
    {
        if (error != 0)
        {
            throw new IOException($"Restart Manager error {error}.", error);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct RmProcessInfo
    {
        public int ProcessId;
        public uint StartTimeLow;
        public uint StartTimeHigh;
        public fixed char AppName[256];
        public fixed char ServiceShortName[64];
        public int ApplicationType;
        public uint AppStatus;
        public uint SessionId;
        public int Restartable;
    }

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial int RmStartSession(out uint session, int flags, char* key);

    [LibraryImport("rstrtmgr.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RmRegisterResources(uint session, uint fileCount, string[] files, uint applicationCount, nint applications, uint serviceCount, nint services);

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial int RmGetList(uint session, out uint needed, ref uint count, RmProcessInfo* info, out uint rebootReasons);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmEndSession(uint session);
}
