using System.ComponentModel;
using System.Diagnostics;

namespace SsayCare.Client;

/// <summary>
/// İki UI süreci (ADR-0017): <c>SsayCare.Tray.exe</c> (tray + yüzen buton, sürekli) ve <c>SsayCare.exe</c> (WPF ana pencere,
/// isteğe bağlı). Aralarında yalnızca oturuma yerel adlandırılmış olaylar vardır. Bunlar yetki taşımaz; Engine'e giden her
/// şey pipe + whitelist üzerinden gider.
/// </summary>
public static class UiProcesses
{
    public const string AppExecutable = "SsayCare.exe";
    public const string TrayExecutable = "SsayCare.Tray.exe";

    public const string AppInstanceName = @"Local\SsayCare.App";
    public const string TrayInstanceName = @"Local\SsayCare.Tray";

    public const string ShowMainSignal = @"Local\SsayCare.App.Show";
    public const string ShowSettingsSignal = @"Local\SsayCare.App.ShowSettings";
    public const string ExitSignal = @"Local\SsayCare.App.Exit";

    /// <summary>Ana pencere doğrudan Ayarlar sayfasıyla açılır.</summary>
    public const string SettingsArgument = "--settings";

    /// <summary>Faz 1 öncesi Run girdisi (<c>SsayCare.exe --background</c>): ana pencere açılmaz, tray süreci başlatılır.</summary>
    public const string LegacyBackgroundArgument = "--background";

    /// <summary>Kardeş yürütülebilir dosyanın yolu: iki süreç aynı klasöre kurulur.</summary>
    public static string PathOf(string executable) => Path.Combine(AppContext.BaseDirectory, executable);

    /// <summary>Çalışan sürecin olayını tetikler; süreç yoksa false.</summary>
    public static bool TrySignal(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var handle))
        {
            return false;
        }

        using (handle)
        {
            handle.Set();
        }

        return true;
    }

    public static bool IsRunning(string instanceName)
    {
        if (!Mutex.TryOpenExisting(instanceName, out var mutex))
        {
            return false;
        }

        mutex.Dispose();
        return true;
    }

    /// <summary>Kardeş süreci başlatır; dosya yoksa ya da başlatılamazsa false (çağıran kullanıcıya bildirir).</summary>
    public static bool TryStart(string executable, string? arguments = null)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(PathOf(executable))
            {
                Arguments = arguments ?? string.Empty,
                UseShellExecute = false,
                WorkingDirectory = AppContext.BaseDirectory,
            });
            return process is not null;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }
}
