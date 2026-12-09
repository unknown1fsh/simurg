using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SsayCare.Client.Monitoring;

public enum CloseOutcome
{
    /// <summary>Pencereye kapanma isteği gönderildi; uygulama kaydetmeyi sorabilir.</summary>
    Asked,

    /// <summary>Penceresi yok: yalnızca zorla sonlandırılabilir.</summary>
    NoWindow,

    Ended,

    /// <summary>Windows bileşeni, kritik süreç, Simurg'un kendisi ya da erişim yok.</summary>
    Protected,

    /// <summary>Süreç artık yok ya da kimliği başka sürece geçti.</summary>
    Gone,
}

public interface IProcessCloser
{
    /// <param name="force">Yalnızca kullanıcı veri kaybı uyarısını onayladıysa <c>true</c>.</param>
    CloseOutcome Close(int processId, string name, bool force);
}

/// <summary>
/// Süreç kapatma, kullanıcı yetkisiyle. Önce pencereye kapanma isteği gönderilir; zorla sonlandırma ayrı onay ister.
/// Windows klasöründeki ve "kritik" işaretli süreçler (sonlandırmak mavi ekran demektir) reddedilir.
/// </summary>
public sealed partial class ProcessCloser : IProcessCloser
{
    public CloseOutcome Close(int processId, string name, bool force)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (!process.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return CloseOutcome.Gone;
            }

            if (IsProtected(process))
            {
                return CloseOutcome.Protected;
            }

            if (force)
            {
                process.Kill();
                return CloseOutcome.Ended;
            }

            return process.CloseMainWindow() ? CloseOutcome.Asked : CloseOutcome.NoWindow;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return CloseOutcome.Gone;
        }
        catch (Win32Exception)
        {
            return CloseOutcome.Protected;
        }
    }

    private static bool IsProtected(Process process)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        return process.Id == Environment.ProcessId
            || process.MainModule?.FileName is not { } path
            || path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
            || !IsProcessCritical(process.Handle, out var critical)
            || critical;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessCritical(nint process, [MarshalAs(UnmanagedType.Bool)] out bool critical);
}
