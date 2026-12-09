using System.Text;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Client.Monitoring;

public enum GuardArea
{
    Startup,
    DefaultBrowser,
    BrowserPolicy,

    /// <summary>Image File Execution Options\Debugger: bir program yerine başkasını çalıştırır.</summary>
    ProgramRedirect,
    ContextMenu,
}

public sealed record GuardChange(GuardArea Area, string Name, string Value);

/// <summary>
/// Değişiklik koruması (ADR-0024 §6): programların sessizce değiştirdiği yerleri kullanıcı yetkisiyle salt okunur izler ve
/// yalnızca bildirir; hiçbir değişikliği geri çevirmez. İlk gözlem başlangıç durumudur ve bildirilmez.
/// </summary>
public sealed class ChangeGuard(IReadOnlyRegistry registry, IReadOnlyList<string> startupFolders)
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string UserChoice = @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice";
    private const string ImageOptions = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";

    private static readonly (RegistryRoot Root, string Key)[] RunKeys =
        [(RegistryRoot.CurrentUser, Run), (RegistryRoot.LocalMachine, Run), (RegistryRoot.LocalMachine, Run32)];

    private static readonly string[] PolicyKeys = [@"Software\Policies\Google\Chrome", @"Software\Policies\Microsoft\Edge", @"Software\Policies\BraveSoftware\Brave"];
    private static readonly string[] PolicyValues = ["HomepageLocation", "NewTabPageLocation", "DefaultSearchProviderSearchURL"];
    private static readonly string[] MenuKeys = [@"Software\Classes\*\shell", @"Software\Classes\Directory\shell", @"Software\Classes\Directory\Background\shell"];
    private static readonly RegistryRoot[] Roots = [RegistryRoot.CurrentUser, RegistryRoot.LocalMachine];

    private Dictionary<string, GuardChange>? _last;

    public static ChangeGuard ForThisUser() => new(
        new Uninstall.UserRegistryReader(),
        [Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)]);

    /// <summary>Son gözlemden beri eklenen ya da değeri değişenler. Silinenler bildirilmez.</summary>
    public IReadOnlyList<GuardChange> Observe()
    {
        var current = new Dictionary<string, GuardChange>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, change) in Read())
        {
            current[id] = change;
        }

        var changes = _last is null
            ? []
            : current.Where(c => !_last.TryGetValue(c.Key, out var before) || before.Value != c.Value.Value).Select(static c => c.Value).ToList();
        _last = current;
        return changes;
    }

    /// <summary>Koruma kapatılıp açılınca aradaki değişiklikler yeni sayılmaz.</summary>
    public void Reset() => _last = null;

    private IEnumerable<(string Id, GuardChange Change)> Read()
    {
        foreach (var (root, path) in RunKeys)
        {
            var key = new RegistryKeyPath(root, path);
            foreach (var name in registry.GetValueNames(key))
            {
                yield return Entry(GuardArea.Startup, key, name, name);
            }
        }

        foreach (var file in startupFolders.Where(Directory.Exists).SelectMany(Directory.EnumerateFiles))
        {
            yield return (file, new GuardChange(GuardArea.Startup, Path.GetFileNameWithoutExtension(file), file));
        }

        yield return Entry(GuardArea.DefaultBrowser, new RegistryKeyPath(RegistryRoot.CurrentUser, UserChoice), "ProgId", "https");

        foreach (var root in Roots)
        {
            foreach (var key in PolicyKeys.Select(p => new RegistryKeyPath(root, p)))
            {
                foreach (var name in PolicyValues.Where(v => registry.GetValue(new RegistryValuePath(key, v)) is not null))
                {
                    yield return Entry(GuardArea.BrowserPolicy, key, name, name);
                }
            }

            foreach (var key in MenuKeys.Select(p => new RegistryKeyPath(root, p)))
            {
                foreach (var name in registry.GetSubKeyNames(key))
                {
                    yield return Entry(GuardArea.ContextMenu, key.Child(name).Child("command"), string.Empty, name);
                }
            }
        }

        var options = new RegistryKeyPath(RegistryRoot.LocalMachine, ImageOptions);
        foreach (var program in registry.GetSubKeyNames(options))
        {
            if (registry.GetValue(new RegistryValuePath(options.Child(program), "Debugger")) is not null)
            {
                yield return Entry(GuardArea.ProgramRedirect, options.Child(program), "Debugger", program);
            }
        }
    }

    private (string Id, GuardChange Change) Entry(GuardArea area, RegistryKeyPath key, string valueName, string name)
    {
        var path = new RegistryValuePath(key, valueName);
        return (path.ToString(), new GuardChange(area, name, registry.GetValue(path) is { } v ? Encoding.Unicode.GetString(v.Span).TrimEnd('\0') : string.Empty));
    }
}
