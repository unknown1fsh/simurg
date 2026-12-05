using System.Globalization;

namespace SsayCare.Client.Automation;

/// <summary>
/// Zamanlanmış çalıştırmanın kaydı (ADR-0021 §6): kimse ekranda değildir, sonuç yalnızca bu dosyaya yazılır.
/// Dosya 256 KB'ı geçince bir önceki <c>.old</c> olarak saklanır; disk dolmaz.
/// </summary>
public sealed class ScheduledRunLog(string path)
{
    public const long MaxBytes = 256 * 1024;

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SsayCare", "logs", "scheduled.log");

    public void Append(DateTimeOffset at, string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var info = new FileInfo(path);
        if (info.Exists && info.Length > MaxBytes)
        {
            File.Move(path, path + ".old", overwrite: true);
        }

        var clean = line.ReplaceLineEndings(" ");
        File.AppendAllText(path, $"{at.ToString("u", CultureInfo.InvariantCulture)} {clean}{Environment.NewLine}");
    }
}
