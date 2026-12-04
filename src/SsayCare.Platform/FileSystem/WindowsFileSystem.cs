using SsayCare.Core.Ports;

namespace SsayCare.Platform.FileSystem;

/// <summary>Salt okuma dosya sistemi. Reparse point'ler girdi olarak döner; içlerine inilmez.</summary>
public sealed class WindowsFileSystem : IReadOnlyFileSystem
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
    };

    public FileSystemEntry? GetEntry(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        FileSystemInfo info = new FileInfo(path);
        if (!info.Exists)
        {
            info = new DirectoryInfo(path);
            if (!info.Exists)
            {
                return null;
            }
        }

        return ToEntry(info);
    }

    public IEnumerable<FileSystemEntry> EnumerateEntries(string directory)
    {
        var self = GetEntry(directory);
        if (self is null || !self.IsDirectory || self.IsReparsePoint)
        {
            // Bir junction'ın içini listelemek, hedef diskte işlem yapmanın ilk adımıdır.
            return [];
        }

        return Enumerate(directory);
    }

    public string? ReadSmallTextFile(string path, int maxBytes)
    {
        var entry = GetEntry(path);
        if (entry is null || entry.IsDirectory || entry.IsReparsePoint || entry.IsCloudPlaceholder || entry.Length > maxBytes)
        {
            return null;
        }

        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IEnumerable<FileSystemEntry> Enumerate(string directory)
    {
        IEnumerable<FileSystemInfo> infos;
        try
        {
            infos = new DirectoryInfo(directory).EnumerateFileSystemInfos("*", Options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var info in infos)
        {
            yield return ToEntry(info);
        }
    }

    // FileSystemInfo öznitelikleri bağlantının kendisine aittir (hedefi izlemez).
    private static FileSystemEntry ToEntry(FileSystemInfo info) =>
        new(
            info.FullName,
            info is DirectoryInfo,
            info is FileInfo file ? file.Length : 0,
            info.Attributes,
            info.LastWriteTimeUtc,
            info.LastAccessTimeUtc);
}
