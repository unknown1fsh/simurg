using System.ComponentModel;
using System.Diagnostics;

namespace SsayCare.Client.Tools;

/// <summary>
/// Windows Sandbox başlatıcı (ADR-0021 §9). Özellik Windows'un kendisidir; uygulama yalnızca varsa başlatır. Yoksa
/// "Windows özellikleri" penceresini açabilir; özelliği kendisi açmaz (yönetici + yeniden başlatma gerektirir).
/// </summary>
public sealed class SandboxLauncher(string systemDirectory)
{
    public static SandboxLauncher ForThisPc() => new(Environment.SystemDirectory);

    public string SandboxPath => Path.Combine(systemDirectory, "WindowsSandbox.exe");

    public string FeaturesPath => Path.Combine(systemDirectory, "OptionalFeatures.exe");

    public bool IsAvailable => File.Exists(SandboxPath);

    public bool Launch() => Start(SandboxPath);

    public bool OpenWindowsFeatures() => Start(FeaturesPath);

    private static bool Start(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception)
        {
            // Kullanıcı UAC'yi reddetti ya da başlatılamadı.
            return false;
        }
    }
}
