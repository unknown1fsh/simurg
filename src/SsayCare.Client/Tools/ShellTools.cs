using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SsayCare.Client.Tools;

/// <summary>Geri Dönüşüm Kutusu ve Windows'un geri yükleme pencereleri. Onay ve yetki istemi Windows'undur.</summary>
public interface IShellTools
{
    /// <summary>Okunamazsa <c>null</c>.</summary>
    (long Bytes, long Items)? RecycleBinSize();

    /// <summary>Windows'un kendi onay penceresiyle boşaltır; kullanıcı vazgeçerse <c>false</c>.</summary>
    bool EmptyRecycleBin();

    /// <summary>Sistem Koruması penceresi: geri yükleme noktası oluşturma ve koruma ayarı.</summary>
    bool OpenSystemProtection();

    /// <summary>Sistem Geri Yükleme sihirbazı.</summary>
    bool OpenSystemRestore();
}

public sealed partial class ShellTools : IShellTools
{
    public (long Bytes, long Items)? RecycleBinSize()
    {
        var info = new RecycleBinInfo { Size = Marshal.SizeOf<RecycleBinInfo>() };
        return SHQueryRecycleBinW(null, ref info) == 0 ? (info.Bytes, info.Items) : null;
    }

    public bool EmptyRecycleBin() => SHEmptyRecycleBinW(0, null, 0) == 0;

    public bool OpenSystemProtection() => Start("SystemPropertiesProtection.exe");

    public bool OpenSystemRestore() => Start("rstrui.exe");

    private static bool Start(string executable)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, executable)) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception)
        {
            // Dosya yok ya da kullanıcı yetki istemini reddetti.
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleBinInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHQueryRecycleBinW(string? root, ref RecycleBinInfo info);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHEmptyRecycleBinW(nint owner, string? root, uint flags);
}
