using System.Buffers.Binary;
using System.Management;
using System.Runtime.InteropServices;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Core.Safety;
using Windows.Win32.Foundation;
using Windows.Win32.System.Restore;

namespace SsayCare.Platform.RestorePoints;

/// <summary>
/// Sistem geri yükleme noktası (ADR-0010). Windows'un sıklık sınırı (<c>SystemRestorePointCreationFrequency</c>,
/// varsayılan 24 saat) değiştirilmez. Sınır içinde API başarı döner ama önceki noktanın sıra numarasını verir;
/// bu yüzden başarı, sıra numarasının artmasıyla ölçülür.
/// </summary>
public sealed class RestorePointService(IReadOnlyRegistry registry) : IRestorePointService
{
    private const int MaxDescriptionLength = 255;

    public Task<RestorePointStatus> GetStatusAsync(CancellationToken ct) =>
        Task.Run(Status, ct);

    // Durum sorgusu salt bilgidir: listeleme reddedilirse komut başarısız olmaz, "bilinmiyor" döner.
    // Oluşturma yolu (Create) ise hatayı yukarı taşır; orada sessiz devam etmek yasak.
    private RestorePointStatus Status()
    {
        var enabled = IsProtectionEnabled();
        try
        {
            return new RestorePointStatus(enabled, QueryLatest());
        }
        catch (Exception ex) when (ex is RestorePointException or UnauthorizedAccessException)
        {
            return new RestorePointStatus(enabled, null, LatestKnown: false);
        }
    }

    public Task<RestorePointResult> CreateAsync(string description, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        return Task.Run(() => Create(description), ct);
    }

    private RestorePointResult Create(string description)
    {
        if (!IsProtectionEnabled())
        {
            return new RestorePointResult(RestorePointOutcome.ProtectionDisabled, null);
        }

        var before = QueryLatest();
        var text = description.Length > MaxDescriptionLength ? description[..MaxDescriptionLength] : description;

        if (!SetRestorePoint(RESTOREPOINTINFO_EVENT_TYPE.BEGIN_SYSTEM_CHANGE, RESTOREPOINTINFO_TYPE.MODIFY_SETTINGS, 0, text, out var status))
        {
            return status.nStatus == WIN32_ERROR.ERROR_SERVICE_DISABLED
                ? new RestorePointResult(RestorePointOutcome.ProtectionDisabled, before)
                : new RestorePointResult(RestorePointOutcome.Failed, before, status.nStatus.ToString());
        }

        // Nokta zaten oluşturuldu; END çağrısı yalnızca işlemi kapatır.
        SetRestorePoint(RESTOREPOINTINFO_EVENT_TYPE.END_SYSTEM_CHANGE, RESTOREPOINTINFO_TYPE.MODIFY_SETTINGS, status.llSequenceNumber, text, out _);

        var after = QueryLatest();
        if (before is not null && (after is null || after.SequenceNumber <= before.SequenceNumber))
        {
            return new RestorePointResult(RestorePointOutcome.SkippedFrequencyLimit, before);
        }

        return after is null
            ? new RestorePointResult(RestorePointOutcome.Failed, null, "Restore point not visible after creation.")
            : new RestorePointResult(RestorePointOutcome.Created, after);
    }

    // DOĞRULA: RPSessionInterval'ın System Protection durumunu her sürümde yansıttığı. Bilinmiyorsa (değer yok)
    // etkin varsayılır ve kesin cevabı SRSetRestorePoint'in ERROR_SERVICE_DISABLED dönüşü verir.
    private bool IsProtectionEnabled()
    {
        if (ReadDWord(KnownRegistryKeys.SystemRestorePolicy, "DisableSR") == 1)
        {
            return false;
        }

        return ReadDWord(KnownRegistryKeys.SystemRestore, "RPSessionInterval") is not 0;
    }

    private uint? ReadDWord(RegistryKeyPath key, string name)
    {
        var value = registry.GetValue(new RegistryValuePath(key, name));
        return value is { Type: RegistryValueType.DWord } && value.Span.Length >= 4
            ? BinaryPrimitives.ReadUInt32LittleEndian(value.Span)
            : null;
    }

    private static RestorePointInfo? QueryLatest()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                new ManagementScope(@"\\.\root\default"),
                new ObjectQuery("SELECT SequenceNumber, Description, CreationTime FROM SystemRestore"));
            using var results = searcher.Get();

            RestorePointInfo? latest = null;
            foreach (var item in results.Cast<ManagementBaseObject>())
            {
                using (item)
                {
                    var sequence = Convert.ToInt64(item["SequenceNumber"], System.Globalization.CultureInfo.InvariantCulture);
                    if (latest is null || sequence > latest.SequenceNumber)
                    {
                        var created = ManagementDateTimeConverter.ToDateTime((string)item["CreationTime"]);
                        latest = new RestorePointInfo(sequence, (string?)item["Description"] ?? string.Empty, new DateTimeOffset(created.ToUniversalTime()));
                    }
                }
            }

            return latest;
        }
        catch (ManagementException ex)
        {
            throw new RestorePointException("Restore points could not be enumerated.", ex);
        }
    }

    private static unsafe bool SetRestorePoint(
        RESTOREPOINTINFO_EVENT_TYPE eventType,
        RESTOREPOINTINFO_TYPE pointType,
        long sequence,
        string description,
        out STATEMGRSTATUS status)
    {
        var info = new RESTOREPOINTINFOW
        {
            dwEventType = eventType,
            dwRestorePtType = pointType,
            llSequenceNumber = sequence,
        };
        var target = info.szDescription.AsSpan();
        description.AsSpan().CopyTo(target);
        target[description.Length] = '\0';

        STATEMGRSTATUS result;
        var ok = SrSetRestorePoint(&info, &result);
        status = result;
        return ok;
    }

    // Microsoft'un önerisi: SrClient.dll yükleme zamanında değil, dinamik olarak bağlanır.
    private static unsafe bool SrSetRestorePoint(RESTOREPOINTINFOW* info, STATEMGRSTATUS* status)
    {
        var library = NativeLibrary.Load("srclient.dll", typeof(RestorePointService).Assembly, DllImportSearchPath.System32);
        try
        {
            var fn = (delegate* unmanaged[Stdcall]<RESTOREPOINTINFOW*, STATEMGRSTATUS*, BOOL>)NativeLibrary.GetExport(library, "SRSetRestorePointW");
            return fn(info, status);
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }
}
