using SsayCare.Core.Ports;
using FileSystemName = System.IO.Enumeration.FileSystemName;

namespace SsayCare.Modules.Cleaning;

internal sealed record ScannedFile(string Path, long Length, DateTimeOffset LastWriteTimeUtc);

/// <summary>
/// Salt okuma tarayıcı. Reparse point'lere ve bulut yer tutucularına inilmez/dokunulmaz; her dosya yol politikasından geçer.
/// </summary>
internal static class FileScanner
{
    /// <summary>Tek hedefte bellek tüketimini sınırlar; aşılırsa kalan dosyalar bir sonraki çalıştırmaya kalır.</summary>
    public const int MaxFilesPerTarget = 200_000;

    public static List<ScannedFile> Scan(IReadOnlyFileSystem fileSystem, CleaningTarget target, PathAuthorization authorization, DateTimeOffset now, CancellationToken ct)
    {
        var result = new List<ScannedFile>();
        foreach (var root in target.Roots)
        {
            var rootEntry = fileSystem.GetEntry(root);
            // Kökün kendisi politikada "kök altında" sayılmaz; her aday dosya aşağıda tek tek doğrulanır.
            if (rootEntry is null || !rootEntry.IsDirectory || rootEntry.IsReparsePoint)
            {
                continue;
            }

            var pending = new Stack<(string Directory, int Depth)>();
            pending.Push((root, 0));
            while (pending.Count > 0 && result.Count < MaxFilesPerTarget)
            {
                ct.ThrowIfCancellationRequested();
                var (directory, depth) = pending.Pop();
                foreach (var entry in fileSystem.EnumerateEntries(directory))
                {
                    if (entry.IsReparsePoint || entry.IsCloudPlaceholder)
                    {
                        continue;
                    }

                    if (entry.IsDirectory)
                    {
                        if (target.Recursive && depth < target.MaxDepth)
                        {
                            pending.Push((entry.FullPath, depth + 1));
                        }

                        continue;
                    }

                    if (IsCandidate(entry, target, now) && authorization.Check(entry.FullPath).Allowed)
                    {
                        result.Add(new ScannedFile(entry.FullPath, entry.Length, entry.LastWriteTimeUtc));
                        if (result.Count >= MaxFilesPerTarget)
                        {
                            break;
                        }
                    }
                }
            }
        }

        return result;
    }

    private static bool IsCandidate(FileSystemEntry entry, CleaningTarget target, DateTimeOffset now)
    {
        if (now - entry.LastWriteTimeUtc < target.MinimumAge)
        {
            return false;
        }

        var name = Path.GetFileName(entry.FullPath);
        return target.Patterns.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true));
    }
}
