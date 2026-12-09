using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using SsayCare.Client.Repair;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;

namespace SsayCare.Client.Tools;

public enum ActivityKind
{
    Started,
    ShutDown,
    Unexpected,
    Sleep,
    Resume,
    RecentFile,
    UsbStorage,
}

/// <param name="When">USB kayıtlarında Windows tarihi yalnızca SYSTEM'e açar: <c>null</c>.</param>
public sealed record Activity(DateTimeOffset? When, ActivityKind Kind, string? Subject = null);

/// <summary>
/// Bu bilgisayardaki etkinlik, salt okunur: açılış/kapanış/uyku (Sistem olay günlüğü), son kullanılan dosyalar ve takılmış
/// USB depolama aygıtları. Günlük <c>wevtutil.exe</c> ile okunur: ek paket gerekmez. Hiçbir şey saklanmaz ya da gönderilmez.
/// </summary>
public sealed class ActivityTimeline(ICommandRunner runner, string systemDirectory, string recentFolder, IReadOnlyRegistry registry)
{
    private const string EventEnd = "</Event>";
    private const int MaxEvents = 200;
    private const int MaxRecentFiles = 100;
    private const string Query =
        "*[System[(Provider[@Name='Microsoft-Windows-Kernel-General'] and (EventID=12 or EventID=13))"
        + " or (Provider[@Name='Microsoft-Windows-Kernel-Power'] and (EventID=41 or EventID=42 or EventID=107))]]";

    private static readonly RegistryKeyPath UsbStorage = new(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Enum\USBSTOR");
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/win/2004/08/events/event";

    public static ActivityTimeline ForThisUser() =>
        new(new ProcessCommandRunner(), Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Recent), new Uninstall.UserRegistryReader());

    /// <summary>En yeniden eskiye; tarihi bilinmeyenler sonda.</summary>
    public async Task<IReadOnlyList<Activity>> ReadAsync(CancellationToken ct)
    {
        var lines = new LineCollector();
        await runner.RunAsync(
            Path.Combine(systemDirectory, "wevtutil.exe"),
            ["qe", "System", "/q:" + Query, "/f:xml", "/rd:true", "/c:" + MaxEvents.ToString(CultureInfo.InvariantCulture)],
            lines,
            ct).ConfigureAwait(false);
        return [.. ParseEvents(string.Join('\n', lines.Snapshot())).Concat(RecentFiles()).OrderByDescending(static a => a.When), .. UsbDevices()];
    }

    /// <summary>wevtutil olayları köksüz ve çıktı yönlendirilince satır sonu olmadan art arda yazar; tanınmayan parça atlanır.</summary>
    private static IEnumerable<Activity> ParseEvents(string output) =>
        output.Split(EventEnd).Select(static e => ParseEvent(e + EventEnd)).OfType<Activity>();

    private static Activity? ParseEvent(string xml)
    {
        try
        {
            var system = XElement.Parse(xml).Element(Ns + "System");
            ActivityKind? kind = (string?)system?.Element(Ns + "EventID") switch
            {
                "12" => ActivityKind.Started,
                "13" => ActivityKind.ShutDown,
                "41" => ActivityKind.Unexpected,
                "42" => ActivityKind.Sleep,
                "107" => ActivityKind.Resume,
                _ => null,
            };
            return kind is { } k && DateTimeOffset.TryParse((string?)system!.Element(Ns + "TimeCreated")?.Attribute("SystemTime"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when)
                ? new Activity(when, k)
                : null;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private List<Activity> RecentFiles()
    {
        var folder = new DirectoryInfo(recentFolder);
        return folder.Exists
            ? [.. folder.EnumerateFiles("*.lnk").OrderByDescending(static f => f.LastWriteTimeUtc).Take(MaxRecentFiles)
                .Select(static f => new Activity(f.LastWriteTimeUtc, ActivityKind.RecentFile, Path.GetFileNameWithoutExtension(f.Name)))]
            : [];
    }

    private IEnumerable<Activity> UsbDevices() =>
        from model in registry.GetSubKeyNames(UsbStorage)
        from device in registry.GetSubKeyNames(UsbStorage.Child(model))
        let name = registry.GetValue(new RegistryValuePath(UsbStorage.Child(model).Child(device), "FriendlyName"))
        select new Activity(null, ActivityKind.UsbStorage, name is null ? model : System.Text.Encoding.Unicode.GetString(name.Span).TrimEnd('\0'));

    private sealed class LineCollector : IProgress<string>
    {
        private readonly List<string> _lines = [];

        public void Report(string value)
        {
            lock (_lines)
            {
                _lines.Add(value);
            }
        }

        public List<string> Snapshot()
        {
            lock (_lines)
            {
                return [.. _lines];
            }
        }
    }
}
