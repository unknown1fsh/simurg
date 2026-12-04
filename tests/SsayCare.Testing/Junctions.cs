using System.Diagnostics;

namespace SsayCare.Testing;

public static class Junctions
{
    /// <summary>Dizin junction'ı oluşturur (yönetici yetkisi gerekmez).</summary>
    public static void Create(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, target },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(psi)!;
        process.WaitForExit();
        if (process.ExitCode != 0 || !Directory.Exists(link))
        {
            throw new InvalidOperationException($"mklink /J failed: {process.StandardError.ReadToEnd()}");
        }
    }
}
