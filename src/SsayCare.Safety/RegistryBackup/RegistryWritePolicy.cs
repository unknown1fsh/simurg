using SsayCare.Core.Registry;
using SsayCare.Core.Safety;

namespace SsayCare.Safety.RegistryBackup;

/// <summary>
/// Registry yazma politikası (SAFETY.md §5, §8). COM kayıtları ve güvenliği zayıflatabilecek konumlar kapalıdır.
/// Bir anahtarı silmek, altındaki korumalı konumları da sileceğinden üst anahtar işlemleri de reddedilir.
/// Güçlendirme yönündeki yazmalar (ör. SmartScreen'i açmak) Faz 3'te açık bir izin listesiyle eklenecektir.
/// </summary>
public sealed class RegistryWritePolicy : IRegistryWritePolicy
{
    private static readonly HashSet<string> ComSegments = new(StringComparer.OrdinalIgnoreCase) { "CLSID", "TypeLib", "Interface", "AppID" };

    private static readonly string[] DeniedMachineSubtrees =
    [
        @"SOFTWARE\Policies\Microsoft\Windows Defender",
        @"SOFTWARE\Microsoft\Windows Defender",
        @"SOFTWARE\Policies\Microsoft\WindowsFirewall",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",
        @"SOFTWARE\Policies\Microsoft\FVE",
        @"SYSTEM\CurrentControlSet\Services",
        @"SYSTEM\CurrentControlSet\Control\DeviceGuard",
        @"SYSTEM\CurrentControlSet\Control\SecureBoot",
        @"SYSTEM\CurrentControlSet\Control\Lsa",
        @"SYSTEM\CurrentControlSet\Control\CI",
    ];

    private static readonly (string Key, string Value)[] DeniedMachineValues =
    [
        (@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled"),
        (@"SOFTWARE\Policies\Microsoft\Edge", "SmartScreenEnabled"),
        (@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate"),
        (@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "DisableWindowsUpdateAccess"),
    ];

    public string? Evaluate(RegistryKeyPath key, string? valueName)
    {
        ArgumentNullException.ThrowIfNull(key);
        var segments = key.SubKey.Split('\\', StringSplitOptions.RemoveEmptyEntries);

        if (segments.Any(ComSegments.Contains))
        {
            return "COM registration keys are never modified";
        }

        if (key.Root is RegistryRoot.Users && segments.Length == 0)
        {
            return "HKEY_USERS root";
        }

        if (key.Root != RegistryRoot.LocalMachine)
        {
            return null;
        }

        if (segments.Length == 0)
        {
            return "registry root";
        }

        var normalized = string.Join('\\', segments.Where(static s => !s.Equals("WOW6432Node", StringComparison.OrdinalIgnoreCase)));

        foreach (var denied in DeniedMachineSubtrees)
        {
            if (IsSameOrUnder(normalized, denied) || (valueName is null && IsSameOrUnder(denied, normalized)))
            {
                return $"protected security location '{denied}'";
            }
        }

        foreach (var (deniedKey, deniedValue) in DeniedMachineValues)
        {
            var exact = normalized.Equals(deniedKey, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(valueName, deniedValue, StringComparison.OrdinalIgnoreCase);
            var ancestorDelete = valueName is null && IsSameOrUnder(deniedKey, normalized);
            if (exact || ancestorDelete)
            {
                return $"protected security setting '{deniedKey}\\{deniedValue}'";
            }
        }

        return null;
    }

    private static bool IsSameOrUnder(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
}
