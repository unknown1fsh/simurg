using System.Diagnostics;
using System.Text;

namespace SsayCare.Client.Shredding;

public sealed record VolumeFacts(bool IsFixed, string Format);

/// <summary>Boş alan silmenin dış dünyası: birim bilgisi, klasör ve <c>cipher.exe</c> çalıştırma.</summary>
public interface IWipeEnvironment
{
    VolumeFacts? GetVolume(string root);

    bool DirectoryExists(string path);

    void DeleteDirectory(string path);

    /// <summary>Süreci çalıştırır, her çıktı satırını bildirir, iptalde süreci sonlandırır ve çıkış kodunu döndürür.</summary>
    Task<int> RunAsync(string executable, string arguments, IProgress<string>? output, CancellationToken ct);
}

public enum WipeRefusal
{
    InvalidVolume,
    NotFixed,
    NotNtfs,
    Ssd,
}

public enum WipeOutcome
{
    Completed,
    Failed,
    Cancelled,
}

public sealed record WipeResult(WipeOutcome Outcome, int ExitCode);

/// <summary>
/// Boş alan silme Windows'un kendi aracıyla yapılır: <c>cipher.exe /w</c> boş alanı 0x00, 0xFF ve rastgele veriyle doldurur
/// (CLAUDE.md §1.6: tekerleği yeniden icat etme). Kullanıcı yetkisiyle çalışır. SSD'de reddedilir: aşınma dengeleme yüzünden
/// garanti vermez ve diski boşuna yıpratır; Windows TRIM ile silinen blokları zaten serbest bırakır.
/// VARSAYIM: cipher <c>/w</c> verilen klasörün birimini doldurur ve geçici dosyalarını o klasördeki <c>EFSTMPWP</c> altında
/// tutar; iptal edilirse bu klasör kalır ve biz sileriz. DOĞRULA: Sandbox'ta iptal sonrası artık.
/// </summary>
public sealed class FreeSpaceWiper(IWipeEnvironment environment, IStorageMediaDetector media, string systemDirectory, string tempDirectory)
{
    private const string CipherTempFolder = "EFSTMPWP";

    public static FreeSpaceWiper ForThisPc(IWipeEnvironment environment, IStorageMediaDetector media) =>
        new(environment, media, Environment.SystemDirectory, Path.GetTempPath());

    public WipeRefusal? Check(string root, out StorageMedia detected)
    {
        detected = StorageMedia.Unknown;
        if (!IsVolumeRoot(root))
        {
            return WipeRefusal.InvalidVolume;
        }

        if (environment.GetVolume(root) is not { } volume)
        {
            return WipeRefusal.InvalidVolume;
        }

        if (!volume.IsFixed)
        {
            return WipeRefusal.NotFixed;
        }

        if (!string.Equals(volume.Format, "NTFS", StringComparison.OrdinalIgnoreCase))
        {
            return WipeRefusal.NotNtfs;
        }

        detected = media.Detect(root);
        return detected == StorageMedia.Ssd ? WipeRefusal.Ssd : null;
    }

    public async Task<WipeResult> WipeAsync(string root, IProgress<string>? output, CancellationToken ct)
    {
        if (Check(root, out _) is { } refusal)
        {
            throw new InvalidOperationException("Volume refused: " + refusal);
        }

        var directory = WorkingDirectory(root);
        var leftover = Path.Combine(directory, CipherTempFolder);
        var leftoverExisted = environment.DirectoryExists(leftover);
        try
        {
            var exit = await environment.RunAsync(Path.Combine(systemDirectory, "cipher.exe"), "/w:\"" + directory.TrimEnd('\\') + "\"", output, ct).ConfigureAwait(false);
            return new WipeResult(exit == 0 ? WipeOutcome.Completed : WipeOutcome.Failed, exit);
        }
        catch (OperationCanceledException)
        {
            if (!leftoverExisted && environment.DirectoryExists(leftover))
            {
                environment.DeleteDirectory(leftover);
            }

            return new WipeResult(WipeOutcome.Cancelled, -1);
        }
    }

    /// <summary>Standart kullanıcı C:\ köküne yazamaz: sistem biriminde kullanıcının geçici klasörü kullanılır.</summary>
    internal string WorkingDirectory(string root) =>
        tempDirectory.StartsWith(root[..2], StringComparison.OrdinalIgnoreCase) ? tempDirectory : root[..2] + "\\";

    private static bool IsVolumeRoot(string root) =>
        root.Length is 2 or 3 && char.IsAsciiLetter(root[0]) && root[1] == ':' && (root.Length == 2 || root[2] == '\\');
}

/// <summary>Gerçek sistem: <see cref="DriveInfo"/> ve <see cref="Process"/>.</summary>
public sealed class WindowsWipeEnvironment : IWipeEnvironment
{
    public VolumeFacts? GetVolume(string root)
    {
        try
        {
            var drive = new DriveInfo(root);
            return drive.IsReady ? new VolumeFacts(drive.DriveType == DriveType.Fixed, drive.DriveFormat) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public void DeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // cipher dosyayı hâlâ tutuyor olabilir; bir sonraki silmede yeniden denenir.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public async Task<int> RunAsync(string executable, string arguments, IProgress<string>? output, CancellationToken ct)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(executable, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = OemEncoding(),
                StandardErrorEncoding = OemEncoding(),
            },
        };
        process.OutputDataReceived += (_, e) => Report(e.Data);
        process.ErrorDataReceived += (_, e) => Report(e.Data);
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
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return process.ExitCode;

        void Report(string? line)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                output?.Report(line);
            }
        }
    }

    /// <summary>Konsol araçları OEM kod sayfasıyla yazar (Türkçe Windows'ta 857).</summary>
    private static Encoding OemEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
    }
}
