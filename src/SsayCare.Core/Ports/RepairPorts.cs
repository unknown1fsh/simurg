namespace SsayCare.Core.Ports;

/// <summary>Onarım merkezinin kapalı araç listesi (ADR-0020 §1). Her değer Platform'da sabit bir komut dizisidir.</summary>
public enum RepairTool
{
    /// <summary><c>sfc /scannow</c>.</summary>
    SystemFileCheck,

    /// <summary><c>DISM /Online /Cleanup-Image /RestoreHealth</c>.</summary>
    ComponentStoreRepair,

    /// <summary><c>chkdsk X: /scan</c> (çevrimiçi).</summary>
    DiskScan,

    /// <summary><c>fsutil dirty set X:</c>: sonraki açılışta autochk.</summary>
    DiskCheckAtRestart,

    /// <summary>WU servislerini durdur, <c>SoftwareDistribution</c> ve <c>catroot2</c>'yi yeniden adlandır, başlat.</summary>
    WindowsUpdateReset,

    /// <summary><c>netsh winsock reset</c> + <c>netsh int ip reset</c>.</summary>
    NetworkReset,

    /// <summary>Biriktirici durdur, <c>spool\PRINTERS</c> içeriğini sil, başlat.</summary>
    PrintQueueClear,

    /// <summary><c>DISM /Online /Cleanup-Image /StartComponentCleanup</c> (<c>/ResetBase</c> yok: güncellemeler kaldırılabilir kalır).</summary>
    ComponentStoreCleanup,

    /// <summary>WU servislerini durdur, <c>SoftwareDistribution\Download</c> içeriğini sil, başlat.</summary>
    UpdateDownloadsClear,

    /// <summary><c>Delete-DeliveryOptimizationCache -Force</c> (sabitlenmiş dosyalar kalır).</summary>
    DeliveryOptimizationClear,

    /// <summary><c>powercfg /hibernate off</c>: hiberfil.sys silinir.</summary>
    HibernationOff,

    /// <summary><c>powercfg /hibernate on</c>.</summary>
    HibernationOn,
}

/// <summary>Onarım araçları. Serbest komut yoktur; tek dış girdi sürücü harfidir (yalnızca disk araçları).</summary>
public interface IRepairTools
{
    /// <param name="output">Aracın her çıktı satırı (canlı log).</param>
    Task<ToolRunResult> RunAsync(RepairTool tool, char? drive, IProgress<string>? output, CancellationToken ct);
}
