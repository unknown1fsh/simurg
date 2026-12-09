using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SsayCare.Client.Tools;

/// <param name="UserData">Profilleri içeren klasör.</param>
/// <param name="Process">Uzantısız süreç adı; çalışırken dosyaya yazılmaz.</param>
public sealed record ChromiumBrowser(string Name, string UserData, string Process);

/// <param name="Origin">Tarayıcının yazdığı anahtar (ör. <c>https://site.com:443,*</c>).</param>
public sealed record SiteNotification(ChromiumBrowser Browser, string PreferencesFile, string Profile, string Origin)
{
    public string Site => Origin.Split(',')[0];
}

public enum BlockOutcome
{
    Blocked,

    /// <summary>Tarayıcı açık: kapanırken dosyayı ezerdi. Hiçbir süreç kapatılmaz, kullanıcıdan istenir.</summary>
    BrowserRunning,

    /// <summary>Ayar dosyası okunamadı ya da izin artık yok.</summary>
    Failed,
}

/// <summary>
/// Chromium tabanlı tarayıcılarda bildirim gönderebilen siteler (ADR-0024 §5). Engelleme, tarayıcının kendi "Engelle"
/// seçiminin yazdığı değerdir (<c>setting = 2</c>). Önce <c>Preferences.simurg.bak</c> alınır. Firefox izinleri SQLite'tadır ve
/// desteklenmez.
/// </summary>
public sealed class SiteNotifications(IReadOnlyList<ChromiumBrowser> browsers, Func<string, bool> isRunning)
{
    private const int Allow = 1;
    private const int Block = 2;
    private const long MaxPreferencesBytes = 64 * 1024 * 1024;
    private static readonly string[] ExceptionsPath = ["profile", "content_settings", "exceptions", "notifications"];
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static SiteNotifications ForThisUser()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new(
            [
                new("Google Chrome", Path.Combine(local, "Google", "Chrome", "User Data"), "chrome"),
                new("Microsoft Edge", Path.Combine(local, "Microsoft", "Edge", "User Data"), "msedge"),
                new("Brave", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"), "brave"),
                new("Vivaldi", Path.Combine(local, "Vivaldi", "User Data"), "vivaldi"),
                new("Opera", Path.Combine(roaming, "Opera Software", "Opera Stable"), "opera"),
            ],
            IsProcessRunning);
    }

    public IReadOnlyList<SiteNotification> List()
    {
        var sites = new List<SiteNotification>();
        foreach (var browser in browsers.Where(static b => Directory.Exists(b.UserData)))
        {
            foreach (var folder in Directory.EnumerateDirectories(browser.UserData).Prepend(browser.UserData))
            {
                var file = Path.Combine(folder, "Preferences");
                if (Exceptions(Read(file)) is { } exceptions)
                {
                    sites.AddRange(exceptions
                        .Where(static e => Setting(e.Value) == Allow)
                        .Select(e => new SiteNotification(browser, file, Path.GetFileName(folder), e.Key)));
                }
            }
        }

        return sites;
    }

    public BlockOutcome BlockSite(SiteNotification site)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (isRunning(site.Browser.Process))
        {
            return BlockOutcome.BrowserRunning;
        }

        var root = Read(site.PreferencesFile);
        if (Exceptions(root)?[site.Origin] is not JsonObject entry || Setting(entry) != Allow)
        {
            return BlockOutcome.Failed;
        }

        entry["setting"] = Block;
        var temp = site.PreferencesFile + ".simurg.tmp";
        try
        {
            File.WriteAllText(temp, root!.ToJsonString(Json));
            File.Replace(temp, site.PreferencesFile, site.PreferencesFile + ".simurg.bak");
            return BlockOutcome.Blocked;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            File.Delete(temp);
            return BlockOutcome.Failed;
        }
    }

    private static JsonObject? Exceptions(JsonNode? root)
    {
        try
        {
            foreach (var name in ExceptionsPath)
            {
                root = (root as JsonObject)?[name];
            }

            return root as JsonObject;
        }
        catch (ArgumentException)
        {
            // Yinelenen anahtar: dosya güvenle yeniden yazılamaz.
            return null;
        }
    }

    private static int? Setting(JsonNode? entry) =>
        entry is JsonObject o && o["setting"] is JsonValue value && value.TryGetValue<int>(out var setting) ? setting : null;

    private static JsonNode? Read(string file)
    {
        try
        {
            return new FileInfo(file) is { Exists: true, Length: < MaxPreferencesBytes } ? JsonNode.Parse(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool IsProcessRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes)
        {
            process.Dispose();
        }

        return processes.Length > 0;
    }
}
