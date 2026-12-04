using Microsoft.Win32;

namespace SsayCare.App.Services;

public interface IStartupRegistration
{
    bool IsEnabled { get; }

    void SetEnabled(bool enabled);
}

/// <summary>
/// "Windows ile başlat": kullanıcının kendi HKCU Run anahtarı (yükseltme gerekmez). Görev Yöneticisi'nin
/// Başlangıç sekmesi bu girdiyi gösterir ve kullanıcı oradan da kapatabilir.
/// </summary>
public sealed class StartupRegistration(string executablePath) : IStartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SsayCare";

    /// <summary>Windows ile başlarken ana pencere açılmaz; yalnızca tray ve yüzen buton.</summary>
    public const string BackgroundArgument = "--background";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string value && value.Contains(executablePath, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            key.SetValue(ValueName, $"\"{executablePath}\" {BackgroundArgument}", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
