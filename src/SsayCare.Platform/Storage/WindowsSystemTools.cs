using System.Diagnostics;
using SsayCare.Core.Ports;

namespace SsayCare.Platform.Storage;

/// <summary>
/// Windows'un kendi bakım araçları. Komut satırları burada sabit kurulur; dışarıdan gelen hiçbir metin argümana
/// geçmez (sürücü harfi A–Z ile sınırlıdır). Araç yolu System32'den mutlak verilir (PATH araması yok).
/// </summary>
public sealed class WindowsSystemTools : ISystemTools
{
    private const int MaxOutputChars = 16 * 1024;

    public async Task<ToolRunResult> OptimizeVolumeAsync(char driveLetter, CancellationToken ct)
    {
        var letter = char.ToUpperInvariant(driveLetter);
        if (letter is < 'A' or > 'Z')
        {
            throw new ArgumentOutOfRangeException(nameof(driveLetter), driveLetter, "Drive letter must be A-Z.");
        }

        var defrag = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "defrag.exe");
        var start = new ProcessStartInfo(defrag)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(letter + ":");
        start.ArgumentList.Add("/O");

        using var process = Process.Start(start) ?? throw new InvalidOperationException("defrag.exe could not be started.");
        var output = process.StandardOutput.ReadToEndAsync(ct);
        _ = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Windows'un optimizasyon motoru kesintiye dayanıklıdır (zamanlanmış bakım da durdurulabilir).
            process.Kill(entireProcessTree: true);
            throw;
        }

        var text = await output.ConfigureAwait(false);
        return new ToolRunResult(process.ExitCode, text.Length > MaxOutputChars ? text[..MaxOutputChars] : text);
    }
}
