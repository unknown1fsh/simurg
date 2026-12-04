using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;

namespace SsayCare.Modules.Cleaning.Browsers;

/// <summary>
/// Kurulu tarayıcıların profillerini salt okuma bulur. Profil listesi kullanıcının düzenleyebildiği dosyalardan
/// gelebildiği için sonuçlar <see cref="FileCleaningAction"/> tarafında çağıranın AppData ağacıyla sınırlandırılır.
/// </summary>
public static class BrowserLocator
{
    private const int MaxIniBytes = 64 * 1024;

    private sealed record ChromiumBrowser(string Id, string Name, string Process, Func<UserFolders, string> UserData, Func<UserFolders, string>? CacheMirror = null);

    private static readonly ChromiumBrowser[] MultiProfile =
    [
        new("chrome", "Google Chrome", "chrome", u => Path.Combine(u.LocalAppData, "Google", "Chrome", "User Data")),
        new("edge", "Microsoft Edge", "msedge", u => Path.Combine(u.LocalAppData, "Microsoft", "Edge", "User Data")),
        new("brave", "Brave", "brave", u => Path.Combine(u.LocalAppData, "BraveSoftware", "Brave-Browser", "User Data")),
        new("vivaldi", "Vivaldi", "vivaldi", u => Path.Combine(u.LocalAppData, "Vivaldi", "User Data")),
    ];

    // Opera tek profillidir: profil Roaming'de, önbellek Local'de aynı göreli yolda.
    private static readonly ChromiumBrowser[] SingleProfile =
    [
        new("opera", "Opera", "opera", u => Path.Combine(u.RoamingAppData, "Opera Software", "Opera Stable"), u => Path.Combine(u.LocalAppData, "Opera Software", "Opera Stable")),
        new("opera-gx", "Opera GX", "opera", u => Path.Combine(u.RoamingAppData, "Opera Software", "Opera GX Stable"), u => Path.Combine(u.LocalAppData, "Opera Software", "Opera GX Stable")),
    ];

    public static IReadOnlyList<BrowserProfile> Find(UserFolders user, IReadOnlyFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(fileSystem);
        var result = new List<BrowserProfile>();

        foreach (var browser in MultiProfile)
        {
            var userData = browser.UserData(user);
            foreach (var entry in fileSystem.EnumerateEntries(userData))
            {
                var name = Path.GetFileName(entry.FullPath);
                var isProfile = entry.IsDirectory && !entry.IsReparsePoint &&
                                (name == "Default" || name.StartsWith("Profile ", StringComparison.Ordinal)) &&
                                fileSystem.GetEntry(Path.Combine(entry.FullPath, "Preferences")) is { IsDirectory: false };
                if (isProfile)
                {
                    result.Add(new BrowserProfile(browser.Id, browser.Name, browser.Process, BrowserEngine.Chromium, name, ToKey(name), entry.FullPath, entry.FullPath));
                }
            }
        }

        foreach (var browser in SingleProfile)
        {
            var profile = browser.UserData(user);
            if (fileSystem.GetEntry(profile) is { IsDirectory: true, IsReparsePoint: false })
            {
                result.Add(new BrowserProfile(browser.Id, browser.Name, browser.Process, BrowserEngine.Chromium, "Default", "default", profile, browser.CacheMirror!(user)));
            }
        }

        result.AddRange(FindFirefox(user, fileSystem));
        return result;
    }

    /// <summary>Bulgu kimliği için profil adını sadeleştirir: <c>Profile 2</c> → <c>profile-2</c>.</summary>
    internal static string ToKey(string profileName)
    {
        var builder = new StringBuilder(profileName.Length);
        foreach (var c in profileName.ToLowerInvariant())
        {
            builder.Append(char.IsAsciiLetterOrDigit(c) ? c : '-');
        }

        var key = builder.ToString().Trim('-');
        return key.Length == 0 ? "profile" : key;
    }

    private static IEnumerable<BrowserProfile> FindFirefox(UserFolders user, IReadOnlyFileSystem fileSystem)
    {
        var roamingRoot = Path.Combine(user.RoamingAppData, "Mozilla", "Firefox");
        var localRoot = Path.Combine(user.LocalAppData, "Mozilla", "Firefox");
        var ini = fileSystem.ReadSmallTextFile(Path.Combine(roamingRoot, "profiles.ini"), MaxIniBytes);
        if (ini is null)
        {
            yield break;
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in ParseIni(ini).Where(static s => s.Name.StartsWith("Profile", StringComparison.OrdinalIgnoreCase)))
        {
            if (!section.Values.TryGetValue("Path", out var relative) || section.Values.GetValueOrDefault("IsRelative") != "1")
            {
                // Mutlak yollu profiller atlanır: konumu doğrulanamaz.
                continue;
            }

            var profileDir = ResolveInside(roamingRoot, relative);
            var cacheDir = ResolveInside(localRoot, relative);
            if (profileDir is null || cacheDir is null || fileSystem.GetEntry(profileDir) is not { IsDirectory: true, IsReparsePoint: false })
            {
                continue;
            }

            var name = section.Values.GetValueOrDefault("Name") ?? Path.GetFileName(profileDir);
            var key = ToKey(name);
            while (!used.Add(key))
            {
                key += "-x";
            }

            yield return new BrowserProfile("firefox", "Mozilla Firefox", "firefox", BrowserEngine.Gecko, name, key, profileDir, cacheDir);
        }
    }

    /// <summary>Göreli yolu kökün içinde çözer; kökten çıkan (<c>..</c>) yollar reddedilir.</summary>
    private static string? ResolveInside(string root, string relative)
    {
        if (Path.IsPathRooted(relative))
        {
            return null;
        }

        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private sealed record IniSection(string Name, Dictionary<string, string> Values);

    private static List<IniSection> ParseIni(string content)
    {
        var sections = new List<IniSection>();
        IniSection? current = null;
        foreach (var raw in content.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#')
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                current = new IniSection(line[1..^1], new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
                sections.Add(current);
                continue;
            }

            var separator = line.IndexOf('=', StringComparison.Ordinal);
            if (current is not null && separator > 0)
            {
                current.Values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }
        }

        return sections;
    }
}
