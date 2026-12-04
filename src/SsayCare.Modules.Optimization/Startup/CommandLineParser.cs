using SsayCare.Core.Actions;

namespace SsayCare.Modules.Optimization.Startup;

/// <summary>
/// Başlangıç komutundan çalıştırılabilir dosya yolunu çıkarır (yalnızca kanıt ve imza denetimi için; hiçbir şey çalıştırılmaz).
/// Ortam değişkenleri servis sürecinin değil, çağıranın klasörleriyle çözülür.
/// </summary>
internal static class CommandLineParser
{
    private static readonly string[] ExecutableExtensions = [".exe", ".com", ".bat", ".cmd"];

    public static string? ExecutablePath(string command, UserFolders user, SystemFolders system)
    {
        ArgumentNullException.ThrowIfNull(command);
        var expanded = Expand(command.Trim(), user, system);
        if (expanded.Length == 0)
        {
            return null;
        }

        if (expanded[0] == '"')
        {
            var end = expanded.IndexOf('"', 1);
            return end > 1 ? Normalize(expanded[1..end]) : null;
        }

        foreach (var extension in ExecutableExtensions)
        {
            var index = expanded.IndexOf(extension, StringComparison.OrdinalIgnoreCase);
            if (index > 0 && (index + extension.Length == expanded.Length || expanded[index + extension.Length] == ' '))
            {
                return Normalize(expanded[..(index + extension.Length)]);
            }
        }

        var space = expanded.IndexOf(' ', StringComparison.Ordinal);
        return Normalize(space > 0 ? expanded[..space] : expanded);
    }

    private static string? Normalize(string path)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            // Yalnızca dosya adı (ör. "rundll32.exe"): Windows'un System32 araması; kanıt olarak tam yol bilinmez.
            return null;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string Expand(string value, UserFolders user, SystemFolders system)
    {
        (string Name, string Value)[] variables =
        [
            ("%LOCALAPPDATA%", user.LocalAppData),
            ("%APPDATA%", user.RoamingAppData),
            ("%USERPROFILE%", user.Profile),
            ("%PROGRAMDATA%", system.ProgramData),
            ("%SYSTEMROOT%", system.Windows),
            ("%WINDIR%", system.Windows),
            ("%PROGRAMFILES%", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
            ("%PROGRAMFILES(X86)%", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)),
        ];

        foreach (var (name, replacement) in variables)
        {
            value = value.Replace(name, replacement, StringComparison.OrdinalIgnoreCase);
        }

        return value;
    }
}
