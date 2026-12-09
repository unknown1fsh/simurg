using System.Globalization;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using SsayCare.Client.Repair;

namespace SsayCare.Client.Automation;

public enum ScheduleTrigger
{
    Weekly,
    Logon,
    Idle,
    Daily,

    /// <summary>Her ayın ilk günü.</summary>
    Monthly,
}

/// <param name="ShutDownAfter">Temizlikten sonra bilgisayar kapatılır; kullanıcı birkaç dakika içinde iptal edebilir.</param>
public sealed record ScheduleOptions(ScheduleTrigger Trigger, DayOfWeek Day = DayOfWeek.Sunday, int Hour = 12, bool ShutDownAfter = false)
{
    public ScheduleOptions Validated() =>
        Hour is < 0 or > 23 || !Enum.IsDefined(Trigger) || !Enum.IsDefined(Day)
            ? throw new ArgumentOutOfRangeException(nameof(Hour), "Invalid schedule.")
            : this;
}

/// <summary>
/// Zamanlanmış bakım (ADR-0021 §6). Görev <b>kullanıcı adına</b>, en az yetkiyle oluşturulur (yönetici gerekmez) ve
/// yalnızca <c>scc.exe quick-clean --scheduled [--shutdown]</c> çalıştırır: Engine bu komutta yalnızca Safe, kullanıcı kapsamlı
/// eylemlerin varsayılan bulgularını uygular. XML sabit şablondur; değişen yalnızca tetikleyici, gün ve saattir.
/// </summary>
public sealed class ScheduledMaintenance(ICommandRunner runner, string systemDirectory, string cliPath)
{
    /// <summary>Eski ad (<c>\SSAY Care\Quick Clean</c>) yükseltmede MSI tarafından silinir; o görev artık var olmayan klasörü gösterir.</summary>
    public const string TaskName = @"\Simurg\Quick Clean";
    public const string ScheduledArgument = "--scheduled";
    public const string ShutdownArgument = "--shutdown";

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public static ScheduledMaintenance ForThisPc() =>
        new(new ProcessCommandRunner(), Environment.SystemDirectory, Path.Combine(AppContext.BaseDirectory, "scc.exe"));

    public async Task<bool> IsScheduledAsync(CancellationToken ct) =>
        await Schtasks(["/Query", "/TN", TaskName], ct).ConfigureAwait(false) == 0;

    /// <summary>Görevi oluşturur ya da değiştirir. Başarısızsa schtasks çıkış kodu döner (0 = başarı).</summary>
    public async Task<int> ScheduleAsync(ScheduleOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? throw new InvalidOperationException("Current user has no SID.");
        var xml = BuildXml(options.Validated(), sid, cliPath, DateTime.Now);
        var file = Path.Combine(Path.GetTempPath(), $"ssaycare-task-{Guid.NewGuid():N}.xml");
        await File.WriteAllTextAsync(file, xml, Encoding.Unicode, ct).ConfigureAwait(false);
        try
        {
            return await Schtasks(["/Create", "/TN", TaskName, "/XML", file, "/F"], ct).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(file);
        }
    }

    public Task<int> RemoveAsync(CancellationToken ct) => Schtasks(["/Delete", "/TN", TaskName, "/F"], ct);

    /// <summary>Görev Zamanlayıcı XML'i. Pil ile başlamaz, pile geçince durur, en fazla 1 saat sürer, üst üste çalışmaz.</summary>
    public static string BuildXml(ScheduleOptions options, string userSid, string cliPath, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(userSid);
        if (!Path.IsPathFullyQualified(cliPath))
        {
            throw new ArgumentException("The CLI path must be absolute.", nameof(cliPath));
        }

        var task = new XElement(Ns + "Task",
            new XAttribute("version", "1.2"),
            new XElement(Ns + "RegistrationInfo",
                new XElement(Ns + "Description", "Simurg quick clean (Safe items only).")),
            new XElement(Ns + "Triggers", Trigger(options.Validated(), userSid, now)),
            new XElement(Ns + "Principals",
                new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                    new XElement(Ns + "UserId", userSid),
                    new XElement(Ns + "LogonType", "InteractiveToken"),
                    new XElement(Ns + "RunLevel", "LeastPrivilege"))),
            new XElement(Ns + "Settings",
                new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Ns + "DisallowStartIfOnBatteries", "true"),
                new XElement(Ns + "StopIfGoingOnBatteries", "true"),
                // Kaçırılan görev açılışta çalışır; kapatma seçiliyse bilgisayarı açar açmaz kapatırdı (ADR-0024 §8).
                new XElement(Ns + "StartWhenAvailable", options.ShutDownAfter ? "false" : "true"),
                new XElement(Ns + "AllowStartOnDemand", "true"),
                new XElement(Ns + "Enabled", "true"),
                new XElement(Ns + "Hidden", "false"),
                new XElement(Ns + "ExecutionTimeLimit", "PT1H"),
                new XElement(Ns + "Priority", "7"),
                options.Trigger == ScheduleTrigger.Idle
                    ? new XElement(Ns + "IdleSettings",
                        new XElement(Ns + "StopOnIdleEnd", "true"),
                        new XElement(Ns + "RestartOnIdle", "false"))
                    : null),
            new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                new XElement(Ns + "Exec",
                    new XElement(Ns + "Command", cliPath),
                    new XElement(Ns + "Arguments", "quick-clean " + ScheduledArgument + (options.ShutDownAfter ? " " + ShutdownArgument : string.Empty)))));

        return new XDeclaration("1.0", "UTF-16", null) + Environment.NewLine + task;
    }

    private static XElement Trigger(ScheduleOptions options, string userSid, DateTime now) => options.Trigger switch
    {
        ScheduleTrigger.Weekly => Calendar(options, now, new XElement(Ns + "ScheduleByWeek",
            new XElement(Ns + "DaysOfWeek", new XElement(Ns + options.Day.ToString())),
            new XElement(Ns + "WeeksInterval", "1"))),
        ScheduleTrigger.Daily => Calendar(options, now, new XElement(Ns + "ScheduleByDay",
            new XElement(Ns + "DaysInterval", "1"))),
        ScheduleTrigger.Monthly => Calendar(options, now, new XElement(Ns + "ScheduleByMonth",
            new XElement(Ns + "DaysOfMonth", new XElement(Ns + "Day", "1")),
            new XElement(Ns + "Months", CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Where(static m => m.Length > 0).Select(static m => new XElement(Ns + m))))),
        ScheduleTrigger.Logon => new XElement(Ns + "LogonTrigger",
            new XElement(Ns + "Enabled", "true"),
            new XElement(Ns + "UserId", userSid),
            new XElement(Ns + "Delay", "PT10M")),
        ScheduleTrigger.Idle => new XElement(Ns + "IdleTrigger",
            new XElement(Ns + "Enabled", "true")),
        _ => throw new ArgumentOutOfRangeException(nameof(options)),
    };

    private static XElement Calendar(ScheduleOptions options, DateTime now, XElement schedule) => new(Ns + "CalendarTrigger",
        new XElement(Ns + "StartBoundary", now.Date.AddHours(options.Hour).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)),
        new XElement(Ns + "Enabled", "true"),
        schedule);

    private Task<int> Schtasks(IReadOnlyList<string> arguments, CancellationToken ct) =>
        runner.RunAsync(Path.Combine(systemDirectory, "schtasks.exe"), arguments, null, ct);
}
