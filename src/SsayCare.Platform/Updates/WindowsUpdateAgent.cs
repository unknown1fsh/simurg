using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using SsayCare.Core.Ports;

namespace SsayCare.Platform.Updates;

/// <summary>
/// Windows Update Agent COM API (<c>Microsoft.Update.Session</c>) üzerinden sürücü arama ve kurma (ADR-0020 §3b).
/// IDispatch ile geç bağlanır: tip kitaplığı (wuapi.dll) Windows'un parçasıdır, ayrı interop derlemesi gerekmez.
/// WUA'nın eşzamanlı Search/Download/Install çağrıları kesilemez; iptal yalnızca adımlar arasında denetlenir.
/// DOĞRULA: WUA nesneleri servis (MTA) iş parçacığından sorunsuz çağrılır — PowerShell'in Microsoft.Update.Session
/// kullanımı da MTA'dır.
/// </summary>
public sealed class WindowsUpdateAgent : IWindowsUpdateAgent
{
    internal const string ClientId = "SSAY Care";
    private const string DriverCriteria = "IsInstalled=0 and IsHidden=0 and Type='Driver'";

    /// <summary>WUA <c>OperationResultCode</c>: orcSucceeded / orcSucceededWithErrors.</summary>
    private const int Succeeded = 2;
    private const int SucceededWithErrors = 3;

    public Task<IReadOnlyList<AvailableUpdate>> SearchDriversAsync(CancellationToken ct) =>
        Task.Run(
            () =>
            {
                var searcher = Wua.Session().CreateUpdateSearcher();
                searcher.Online = true;
                object updates = searcher.Search(DriverCriteria).Updates;
                return Wua.Updates(updates);
            },
            ct);

    public Task<UpdateInstallResult> InstallDriverAsync(string updateId, int revision, IProgress<string>? output, CancellationToken ct)
    {
        // Ölçüt dizesine yalnızca ayrıştırılmış GUID ve tamsayı girer.
        var id = Guid.Parse(updateId).ToString("D", CultureInfo.InvariantCulture);
        return Task.Run(() => Install(id, revision, output, ct), ct);
    }

    private static UpdateInstallResult Install(string id, int revision, IProgress<string>? output, CancellationToken ct)
    {
        try
        {
            var session = Wua.Session();
            var searcher = session.CreateUpdateSearcher();
            searcher.Online = true;
            var criteria = string.Create(CultureInfo.InvariantCulture, $"UpdateID='{id}' and RevisionNumber={revision} and IsInstalled=0");
            var found = searcher.Search(criteria).Updates;
            if ((int)found.Count == 0)
            {
                return new UpdateInstallResult(id, UpdateOperationResult.NotStarted, 0, false);
            }

            var update = found[0];
            if (!(bool)update.EulaAccepted)
            {
                return new UpdateInstallResult(id, UpdateOperationResult.NotStarted, 0, false);
            }

            var collection = Wua.Create("Microsoft.Update.UpdateColl");
            collection.Add(update);

            ct.ThrowIfCancellationRequested();
            output?.Report("Download: " + (string)update.Title);
            var downloader = session.CreateUpdateDownloader();
            downloader.Updates = collection;
            var download = downloader.Download();
            if ((int)download.ResultCode is not (Succeeded or SucceededWithErrors))
            {
                return new UpdateInstallResult(id, (UpdateOperationResult)(int)download.ResultCode, (int)download.HResult, false);
            }

            ct.ThrowIfCancellationRequested();
            output?.Report("Install: " + (string)update.Title);
            var installer = session.CreateUpdateInstaller();
            installer.Updates = collection;
            var install = installer.Install();
            return new UpdateInstallResult(id, (UpdateOperationResult)(int)install.ResultCode, (int)install.HResult, (bool)install.RebootRequired);
        }
        catch (COMException ex)
        {
            return new UpdateInstallResult(id, UpdateOperationResult.Failed, ex.HResult, false);
        }
    }
}

/// <summary>
/// Windows Update durumu, salt okuma ve çevrim dışı (ADR-0020 §3c). Her yöntem bağımsızdır; okunamayan bilgi <c>null</c>.
/// </summary>
public sealed class WindowsUpdateStatusProbe : IUpdateStatusProbe
{
    /// <summary>WUA <c>UpdateOperation</c>: uoInstallation.</summary>
    private const int InstallationOperation = 1;

    public IReadOnlyList<AvailableUpdate>? GetPendingUpdates() => Try(static () =>
    {
        var searcher = Wua.Session().CreateUpdateSearcher();
        searcher.Online = false;
        object updates = searcher.Search("IsInstalled=0 and IsHidden=0 and Type='Software'").Updates;
        return Wua.Updates(updates);
    });

    public IReadOnlyList<UpdateHistoryEntry>? GetRecentHistory(int count) => Try(() =>
    {
        var searcher = Wua.Session().CreateUpdateSearcher();
        var total = (int)searcher.GetTotalHistoryCount();
        var history = searcher.QueryHistory(0, Math.Min(count, total));
        var entries = new List<UpdateHistoryEntry>();
        for (var i = 0; i < (int)history.Count; i++)
        {
            var entry = history[i];
            if ((int)entry.Operation != InstallationOperation)
            {
                continue;
            }

            // WUA tarihleri UTC'dir.
            var date = new DateTimeOffset(DateTime.SpecifyKind((DateTime)entry.Date, DateTimeKind.Utc));
            entries.Add(new UpdateHistoryEntry((string)entry.Title ?? string.Empty, date, (UpdateOperationResult)(int)entry.ResultCode, (int)entry.HResult));
        }

        return (IReadOnlyList<UpdateHistoryEntry>)[.. entries.OrderByDescending(static e => e.Date)];
    });

    public bool? IsRebootPending()
    {
        try
        {
            return (bool)Wua.Create("Microsoft.Update.SystemInfo").RebootRequired;
        }
        catch (COMException)
        {
            return null;
        }
    }

    public IReadOnlyList<VideoDriver>? GetVideoDrivers()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterCompatibility, DriverVersion, DriverDate FROM Win32_VideoController");
            using var results = searcher.Get();
            var drivers = new List<VideoDriver>();
            foreach (var item in results.Cast<ManagementObject>())
            {
                using (item)
                {
                    DateTimeOffset? date = item["DriverDate"] is string cim && cim.Length > 0
                        ? new DateTimeOffset(ManagementDateTimeConverter.ToDateTime(cim))
                        : null;
                    drivers.Add(new VideoDriver(item["Name"] as string ?? "?", item["AdapterCompatibility"] as string, item["DriverVersion"] as string, date));
                }
            }

            return drivers;
        }
        catch (ManagementException)
        {
            return null;
        }
    }

    private static T? Try<T>(Func<T> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (COMException)
        {
            return null;
        }
    }
}

/// <summary>WUA nesnelerine geç bağlanan küçük yardımcılar.</summary>
internal static class Wua
{
    public static dynamic Create(string progId)
    {
        var type = Type.GetTypeFromProgID(progId, throwOnError: true)!;
        return Activator.CreateInstance(type)!;
    }

    public static dynamic Session()
    {
        var session = Create("Microsoft.Update.Session");
        session.ClientApplicationID = WindowsUpdateAgent.ClientId;
        return session;
    }

    public static IReadOnlyList<AvailableUpdate> Updates(object updateCollection)
    {
        dynamic collection = updateCollection;
        var updates = new List<AvailableUpdate>();
        for (var i = 0; i < (int)collection.Count; i++)
        {
            object update = collection[i];
            updates.Add(Map(update));
        }

        return updates;
    }

    private static AvailableUpdate Map(object item)
    {
        dynamic update = item;
        long? size = update.MaxDownloadSize is decimal bytes ? (long)bytes : null;
        string? driverClass = null;
        string? manufacturer = null;
        DateTimeOffset? driverDate = null;

        // Sürücü alanları yalnızca IWindowsDriverUpdate'te vardır; yazılım güncellemesinde okunamaz.
        try
        {
            driverClass = (string?)update.DriverClass;
            manufacturer = (string?)update.DriverManufacturer;
            driverDate = new DateTimeOffset(DateTime.SpecifyKind((DateTime)update.DriverVerDate, DateTimeKind.Utc));
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
        {
        }

        return new AvailableUpdate(
            (string)update.Identity.UpdateID,
            (int)update.Identity.RevisionNumber,
            (string?)update.Title ?? string.Empty,
            driverClass,
            manufacturer,
            driverDate,
            size,
            (bool)update.EulaAccepted);
    }
}
