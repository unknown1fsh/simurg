using SsayCare.Rules;

namespace SsayCare.Client.Automation;

/// <summary>
/// Özel profillerin dosyası (<c>%LOCALAPPDATA%\SsayCare\profiles.json</c>). Yerleşik profiller dosyaya yazılmaz.
/// İçe aktarma katı okuyucudan geçer; aynı kimlikli özel profil içe aktarılanla değiştirilir.
/// </summary>
public sealed class ProfileStore(string path)
{
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SsayCare", "profiles.json");

    public IReadOnlyList<MaintenanceProfile> All() => [.. MaintenanceProfiles.BuiltIn, .. LoadCustom()];

    public MaintenanceProfile? Find(string id) => All().FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<MaintenanceProfile> LoadCustom()
    {
        try
        {
            return File.Exists(path) ? MaintenanceProfiles.Read(File.ReadAllBytes(path)) : [];
        }
        catch (Exception ex) when (ex is RuleFormatException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Dosyadaki profilleri ekler; aynı kimlikli olanları değiştirir. Döndürdüğü sayı içe aktarılan profillerdir.</summary>
    public int Import(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length > MaintenanceProfiles.MaxBytes)
        {
            throw new InvalidDataException("The profile file is missing or too large.");
        }

        var imported = MaintenanceProfiles.Read(File.ReadAllBytes(file));
        var merged = LoadCustom().Where(p => !imported.Any(i => string.Equals(i.Id, p.Id, StringComparison.OrdinalIgnoreCase))).Concat(imported).ToList();
        if (merged.Count > MaintenanceProfiles.MaxProfiles)
        {
            throw new RuleFormatException($"At most {MaintenanceProfiles.MaxProfiles} custom profiles are allowed.");
        }

        Save(merged);
        return imported.Count;
    }

    public void Export(string file) => File.WriteAllText(file, MaintenanceProfiles.Write(LoadCustom()));

    public void Save(IReadOnlyList<MaintenanceProfile> custom)
    {
        var json = MaintenanceProfiles.Write(custom);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
    }
}
