using SsayCare.Rules;

namespace SsayCare.Client.Rules;

/// <summary>
/// İçe aktarılan kuralların dosyası (ADR-0021 §2). Dönüştürme bu süreçte, kullanıcı yetkisiyle yapılır; Engine dosyayı
/// çağıranın kimliğiyle okuyup yeniden doğrular. Yazılan her paket önce okuyucudan geçirilir: Engine'in reddedeceği bir
/// dosya hiç yazılmaz.
/// </summary>
public sealed class ImportedRulesStore(string path)
{
    /// <summary>winapp2.ini topluluk dosyası birkaç MB'tır; sınır bozuk ya da yanlış dosyaya karşıdır.</summary>
    public const long MaxIniBytes = 16 * 1024 * 1024;

    /// <summary>Engine'in okuduğu yerle aynı: <c>%LOCALAPPDATA%\SsayCare\rules\imported.json</c>.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SsayCare", "rules", "imported.json");

    public ImportResult ImportWinapp2(string iniPath)
    {
        var info = new FileInfo(iniPath);
        if (!info.Exists || info.Length > MaxIniBytes)
        {
            throw new InvalidDataException("The winapp2.ini file is missing or too large.");
        }

        var result = Winapp2Importer.Import(File.ReadAllText(iniPath));
        Save(result.Pack);
        return result;
    }

    public RulePack Load()
    {
        try
        {
            return File.Exists(path) ? RulePackReader.Read(File.ReadAllBytes(path), RuleLimits.Imported) : RulePack.Empty;
        }
        catch (Exception ex) when (ex is RuleFormatException or IOException or UnauthorizedAccessException)
        {
            return RulePack.Empty;
        }
    }

    public void Save(RulePack pack)
    {
        var bytes = RulePackWriter.Write(pack);
        RulePackReader.Read(bytes, RuleLimits.Imported);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }

    public void Clear() => File.Delete(path);
}
