using Microsoft.Win32;

namespace SsayCare.Client.Settings;

public interface IStartupRegistration
{
    bool IsEnabled { get; }

    void SetEnabled(bool enabled);
}

/// <summary>
/// "Windows ile başlat": kullanıcının kendi HKCU Run anahtarı (yükseltme gerekmez). Görev Yöneticisi'nin
/// Başlangıç sekmesi bu girdiyi gösterir ve kullanıcı oradan da kapatabilir. Kaydedilen süreç hafif tray sürecidir
/// (<see cref="UiProcesses.TrayExecutable"/>); WPF ana pencere oturum açılışında yüklenmez (ADR-0017).
/// </summary>
public sealed class StartupRegistration(string executablePath) : IStartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Simurg";

    /// <summary>"SSAY Care" adıyla yazılmış girdi; eski kurulum klasöründeki artık var olmayan tray'i gösterir.</summary>
    private const string LegacyValueName = "SsayCare";

    public static StartupRegistration ForTray() => new(UiProcesses.PathOf(UiProcesses.TrayExecutable));

    /// <summary>
    /// Yeniden adlandırma öncesi girdi varsa kullanıcının "Windows ile başlat" seçimini yeni yola taşır ve eskisini siler.
    /// Yalnızca bu uygulamanın kendi değer adına dokunur.
    /// </summary>
    public void MigrateLegacyEntry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key?.GetValue(LegacyValueName) is null)
        {
            return;
        }

        key.SetValue(ValueName, $"\"{executablePath}\"", RegistryValueKind.String);
        key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
    }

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
            key.SetValue(ValueName, $"\"{executablePath}\"", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
