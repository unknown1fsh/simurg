namespace SsayCare.Testing;

/// <summary>Test başına izole geçici dizin. Sadece kendi içeriğini siler; reparse point'lerin içine inmez.</summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SsayCareTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string CreateFile(string relativePath, string content = "x")
    {
        var full = Combine(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        try
        {
            DeleteTree(new DirectoryInfo(Path));
        }
        catch (IOException)
        {
            // Test artığı; bir sonraki çalıştırmada temp temizliği halleder.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void DeleteTree(DirectoryInfo dir)
    {
        foreach (var entry in dir.EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                // Junction/symlink'in kendisi silinir, hedefi asla.
                if (entry is DirectoryInfo d)
                {
                    d.Delete(false);
                }
                else
                {
                    entry.Delete();
                }
            }
            else if (entry is DirectoryInfo sub)
            {
                DeleteTree(sub);
            }
            else
            {
                entry.Attributes = FileAttributes.Normal;
                entry.Delete();
            }
        }

        dir.Delete(false);
    }
}
