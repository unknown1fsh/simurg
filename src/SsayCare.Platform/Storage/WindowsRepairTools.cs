using System.Diagnostics;
using System.Globalization;
using System.ServiceProcess;
using System.Text;
using SsayCare.Core.Ports;

namespace SsayCare.Platform.Storage;

/// <summary>
/// Onarım araçlarının sabit komut dizileri (ADR-0020 §1). Araç yolları System32'den mutlaktır, PATH araması yoktur;
/// dışarıdan gelen tek girdi A–Z ile sınırlı sürücü harfidir.
/// </summary>
public sealed class WindowsRepairTools : IRepairTools
{
    private const int MaxOutputChars = 64 * 1024;
    private static readonly TimeSpan ServiceTimeout = TimeSpan.FromSeconds(60);
    private static readonly string[] WindowsUpdateServices = ["wuauserv", "bits", "cryptsvc", "msiserver"];

    public Task<ToolRunResult> RunAsync(RepairTool tool, char? drive, IProgress<string>? output, CancellationToken ct) =>
        tool switch
        {
            // sfc yönlendirilen çıktısını UTF-16 yazar. DOĞRULA: 24H2.
            RepairTool.SystemFileCheck => RunProcessAsync("sfc.exe", ["/scannow"], Encoding.Unicode, output, ct),
            RepairTool.ComponentStoreRepair => RunProcessAsync("dism.exe", ["/Online", "/Cleanup-Image", "/RestoreHealth"], null, output, ct),
            RepairTool.DiskScan => RunProcessAsync("chkdsk.exe", [Drive(drive), "/scan"], null, output, ct),
            RepairTool.DiskCheckAtRestart => RunProcessAsync("fsutil.exe", ["dirty", "set", Drive(drive)], null, output, ct),
            RepairTool.NetworkReset => NetworkResetAsync(output, ct),
            RepairTool.WindowsUpdateReset => Task.Run(() => WindowsUpdateReset(output), ct),
            RepairTool.PrintQueueClear => Task.Run(() => PrintQueueClear(output), ct),
            RepairTool.ComponentStoreCleanup => RunProcessAsync("dism.exe", ["/Online", "/Cleanup-Image", "/StartComponentCleanup"], null, output, ct),
            RepairTool.UpdateDownloadsClear => Task.Run(() => UpdateDownloadsClear(output), ct),
            RepairTool.DeliveryOptimizationClear => RunProcessAsync(
                @"WindowsPowerShell\v1.0\powershell.exe",
                ["-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop'; Delete-DeliveryOptimizationCache -Force"],
                null,
                output,
                ct),
            RepairTool.HibernationOff => RunProcessAsync("powercfg.exe", ["/hibernate", "off"], null, output, ct),
            RepairTool.HibernationOn => RunProcessAsync("powercfg.exe", ["/hibernate", "on"], null, output, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, null),
        };

    private static string Drive(char? drive)
    {
        var letter = char.ToUpperInvariant(drive ?? throw new ArgumentNullException(nameof(drive)));
        return letter is >= 'A' and <= 'Z' ? letter + ":" : throw new ArgumentOutOfRangeException(nameof(drive), drive, "Drive letter must be A-Z.");
    }

    private static async Task<ToolRunResult> NetworkResetAsync(IProgress<string>? output, CancellationToken ct)
    {
        var winsock = await RunProcessAsync("netsh.exe", ["winsock", "reset"], null, output, ct).ConfigureAwait(false);
        if (!winsock.Succeeded)
        {
            return winsock;
        }

        var ip = await RunProcessAsync("netsh.exe", ["int", "ip", "reset"], null, output, ct).ConfigureAwait(false);
        return new ToolRunResult(ip.ExitCode, winsock.Output + ip.Output);
    }

    /// <summary>
    /// Microsoft'un belgelenmiş WU bileşen sıfırlaması. Klasörler silinmez, zaman damgalı <c>.bak</c> adına taşınır.
    /// Servisler önceki çalışma durumlarına döndürülür (hata olsa da).
    /// </summary>
    private static ToolRunResult WindowsUpdateReset(IProgress<string>? output)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        string[] folders = [Path.Combine(windows, "SoftwareDistribution"), Path.Combine(Environment.SystemDirectory, "catroot2")];
        var log = new StringBuilder();
        var running = StopServices(WindowsUpdateServices, output, log);
        try
        {
            foreach (var folder in folders.Where(Directory.Exists))
            {
                var target = folder + ".bak-" + stamp;
                Directory.Move(folder, target);
                Report(output, log, folder + " -> " + target);
            }

            return new ToolRunResult(0, log.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(output, log, ex.Message);
            return new ToolRunResult(1, log.ToString());
        }
        finally
        {
            StartServices(running, output, log);
        }
    }

    /// <summary>
    /// İndirilmiş güncelleme paketleri; Windows gerekirse yeniden indirir. Servis durmadıysa hiçbir şey silinmez.
    /// <see cref="Directory.Delete(string, bool)"/> bağlantıların içine inmez, yalnızca bağlantıyı siler.
    /// </summary>
    private static ToolRunResult UpdateDownloadsClear(IProgress<string>? output)
    {
        var folder = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution", "Download"));
        var log = new StringBuilder();
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return new ToolRunResult(0, string.Empty);
        }

        var running = StopServices(["wuauserv", "bits"], output, log);
        var failed = 0;
        try
        {
            using var update = new ServiceController("wuauserv");
            if (update.Status != ServiceControllerStatus.Stopped)
            {
                return new ToolRunResult(1, log.ToString());
            }

            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                try
                {
                    if (entry is DirectoryInfo directory)
                    {
                        Directory.Delete(directory.FullName, recursive: !directory.Attributes.HasFlag(FileAttributes.ReparsePoint));
                    }
                    else
                    {
                        entry.Delete();
                    }

                    Report(output, log, entry.Name);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed++;
                    Report(output, log, entry.Name + ": " + ex.Message);
                }
            }
        }
        finally
        {
            StartServices(running, output, log);
        }

        return new ToolRunResult(failed == 0 ? 0 : 1, log.ToString());
    }

    /// <summary>Yalnızca <c>spool\PRINTERS</c> klasörünün doğrudan dosyaları silinir (alt klasör ve bağlantı izlenmez).</summary>
    private static ToolRunResult PrintQueueClear(IProgress<string>? output)
    {
        var queue = Path.Combine(Environment.SystemDirectory, "spool", "PRINTERS");
        var log = new StringBuilder();
        var running = StopServices(["Spooler"], output, log);
        var failed = 0;
        try
        {
            if (Directory.Exists(queue))
            {
                foreach (var file in new DirectoryInfo(queue).EnumerateFiles())
                {
                    if (file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        continue;
                    }

                    try
                    {
                        file.Delete();
                        Report(output, log, file.Name);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        failed++;
                        Report(output, log, file.Name + ": " + ex.Message);
                    }
                }
            }
        }
        finally
        {
            StartServices(running, output, log);
        }

        return new ToolRunResult(failed == 0 ? 0 : 1, log.ToString());
    }

    private static List<string> StopServices(IEnumerable<string> names, IProgress<string>? output, StringBuilder log)
    {
        var running = new List<string>();
        foreach (var name in names)
        {
            using var service = new ServiceController(name);
            try
            {
                if (service.Status != ServiceControllerStatus.Stopped)
                {
                    running.Add(name);
                    service.Stop();
                    service.WaitForStatus(ServiceControllerStatus.Stopped, ServiceTimeout);
                    Report(output, log, name + " stopped");
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException)
            {
                Report(output, log, name + ": " + ex.Message);
            }
        }

        return running;
    }

    private static void StartServices(IEnumerable<string> names, IProgress<string>? output, StringBuilder log)
    {
        foreach (var name in names)
        {
            using var service = new ServiceController(name);
            try
            {
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running, ServiceTimeout);
                Report(output, log, name + " started");
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ServiceProcess.TimeoutException)
            {
                Report(output, log, name + ": " + ex.Message);
            }
        }
    }

    private static void Report(IProgress<string>? output, StringBuilder log, string line)
    {
        output?.Report(line);
        if (log.Length < MaxOutputChars)
        {
            log.AppendLine(line);
        }
    }

    private static async Task<ToolRunResult> RunProcessAsync(string executable, string[] arguments, Encoding? encoding, IProgress<string>? output, CancellationToken ct)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, executable))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding ?? OemEncoding(),
            StandardErrorEncoding = encoding ?? OemEncoding(),
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var log = new StringBuilder();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        lock (log)
        {
            return new ToolRunResult(process.ExitCode, log.ToString());
        }

        void OnLine(string? line)
        {
            // sfc ilerlemeyi satır içinde \r ile günceller; boş ve yalnızca boşluk satırlar atlanır.
            var text = line?.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            lock (log)
            {
                Report(output, log, text);
            }
        }
    }

    /// <summary>Konsol araçları OEM kod sayfasıyla yazar (Türkçe Windows'ta 857).</summary>
    private static Encoding OemEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
    }
}
