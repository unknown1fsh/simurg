using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace SsayCare.Client.FileSweep;

/// <summary>
/// <c>.lnk</c> hedefini <c>IShellLinkW</c> ile okur. <c>Resolve</c> çağrılmaz: Windows hedefi aramaz, kısayol değişmez.
/// <c>WScript.Shell</c> kullanılmadı: ANSI'ye çevirdiği için Türkçe karakterli yolları bozabilir.
/// </summary>
internal static class ShellLink
{
    private const int MaxPath = 1024;

    /// <summary>Hedef bir dosya yolu değilse (ör. Denetim Masası öğesi) ya da okunamazsa <c>null</c>.</summary>
    public static string? TryGetTarget(string shortcut)
    {
        object? link = null;
        try
        {
            link = new ShellLinkObject();
            ((IPersistFile)link).Load(shortcut, 0);
            var buffer = new char[MaxPath];
            ((IShellLinkW)link).GetPath(buffer, buffer.Length, 0, 0);
            var length = Array.IndexOf(buffer, '\0');
            return length > 0 ? new string(buffer, 0, length) : null;
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (link is not null)
            {
                Marshal.FinalReleaseComObject(link);
            }
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLinkObject;

    /// <summary>Yalnızca ilk yöntem kullanılır; vtable sırası korunduğu için geri kalanı tanımlanmaz.</summary>
    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] char[] file, int capacity, nint findData, uint flags);
    }
}
