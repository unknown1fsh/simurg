using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SsayCare.Client.Repair;

/// <summary>Kullanıcı oturumuna ait onarımlar (ADR-0020 §1): Engine'den başlatılsalar SYSTEM profilini onarırlardı.</summary>
public enum UserRepair
{
    /// <summary><c>ipconfig /flushdns</c>.</summary>
    DnsFlush,

    /// <summary><c>ie4uinit.exe -show</c>: simge önbelleğini yeniler.</summary>
    IconCache,

    /// <summary><c>wsreset.exe -i</c>: Microsoft Store önbelleği.</summary>
    StoreReset,
}

/// <summary>Sabit komutu süreç olarak başlatır; çıkış kodunu döndürür.</summary>
public interface ICommandRunner
{
    /// <param name="outputEncoding">Çıktının kodlaması; verilmezse konsolun OEM kod sayfası.</param>
    Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, IProgress<string>? output, CancellationToken ct, Encoding? outputEncoding = null);
}

public sealed class UserRepairs(ICommandRunner runner, string systemDirectory)
{
    public static UserRepairs ForThisPc() => new(new ProcessCommandRunner(), Environment.SystemDirectory);

    public Task<int> RunAsync(UserRepair repair, IProgress<string>? output, CancellationToken ct)
    {
        var (exe, args) = Command(repair);
        return runner.RunAsync(Path.Combine(systemDirectory, exe), args, output, ct);
    }

    internal static (string Executable, string[] Arguments) Command(UserRepair repair) =>
        repair switch
        {
            UserRepair.DnsFlush => ("ipconfig.exe", ["/flushdns"]),
            UserRepair.IconCache => ("ie4uinit.exe", ["-show"]),
            UserRepair.StoreReset => ("wsreset.exe", ["-i"]),
            _ => throw new ArgumentOutOfRangeException(nameof(repair), repair, null),
        };
}

/// <summary>Gerçek süreç: PATH araması yok, kabuk yok, argümanlar liste olarak geçer. Satır başındaki boşluklar korunur:
/// tablo çıktısı sütun konumuyla ayrıştırılır.</summary>
public sealed class ProcessCommandRunner : ICommandRunner
{
    public async Task<int> RunAsync(string executable, IReadOnlyList<string> arguments, IProgress<string>? output, CancellationToken ct, Encoding? outputEncoding = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!Path.IsPathFullyQualified(executable))
        {
            throw new ArgumentException("Executable path must be absolute.", nameof(executable));
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = outputEncoding ?? Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = start };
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
            throw;
        }

        return process.ExitCode;

        void Report(string? line)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                output?.Report(line.TrimEnd());
            }
        }
    }
}
