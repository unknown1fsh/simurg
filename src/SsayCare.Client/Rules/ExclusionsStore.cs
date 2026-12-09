using System.Text;
using SsayCare.Rules;

namespace SsayCare.Client.Rules;

/// <summary>Kullanıcının hariç tutma listesi. Engine'in okuyamayacağı kadar büyük bir liste hiç yazılmaz.</summary>
public sealed class ExclusionsStore(string path)
{
    public static string DefaultPath => CleaningExclusions.FileIn(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public IReadOnlyList<string> Load() => File.Exists(path) ? CleaningExclusions.Parse(File.ReadAllText(path)).Paths : [];

    public void Add(string excluded) => Save(Load().Append(excluded));

    public void Remove(string excluded) => Save(Load().Where(p => !p.Equals(excluded, StringComparison.OrdinalIgnoreCase)));

    private void Save(IEnumerable<string> paths)
    {
        var text = string.Join('\n', CleaningExclusions.Parse(string.Join('\n', paths)).Paths);
        if (Encoding.UTF8.GetByteCount(text) > CleaningExclusions.MaxBytes)
        {
            throw new InvalidDataException("The exclusion list is too long.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }
}
