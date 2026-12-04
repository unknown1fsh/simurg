using System.Globalization;
using System.IO.Hashing;

namespace SsayCare.Client.Duplicates;

/// <summary>Dosyanın NTFS kimliği: aynı anahtar = aynı dosyanın sabit bağlantıları (kopya değil).</summary>
public readonly record struct FileKey(uint VolumeSerial, ulong FileIndex);

public sealed record CandidateFile(string Path, long Size);

/// <summary>Kopya bulucunun dosya sistemi erişimi (test için soyut).</summary>
public interface IDuplicateFileSystem
{
    /// <summary>
    /// Kök altındaki dosyalar. Reparse point'lere inilmez; bulut yer tutucuları (okumak indirmeyi tetikler) ve sistem
    /// dosyaları listelenmez.
    /// </summary>
    IEnumerable<CandidateFile> EnumerateFiles(string root, CancellationToken ct);

    /// <summary>Okunamazsa <c>null</c>.</summary>
    FileKey? GetKey(string path);

    /// <summary>Başkalarının yazmasına izin veren salt okuma akışı.</summary>
    Stream OpenRead(string path);
}

/// <summary>Aynı içerikli dosyalar. <see cref="Hash"/> tam içeriğin XxHash3 değeridir.</summary>
public sealed record DuplicateGroup(long Size, string Hash, IReadOnlyList<string> Paths)
{
    /// <summary>Biri dışında hepsi kaldırılırsa kazanılan alan.</summary>
    public long Reclaimable => Size * (Paths.Count - 1);
}

public sealed record DuplicateScanResult(IReadOnlyList<DuplicateGroup> Groups, int FilesScanned, int Unreadable);

/// <summary>
/// Kademeli kopya arama (ADR-0020 §5): boyut → ilk ve son 64 KB'ın karması → tam içerik karması. Yalnızca bir önceki
/// adımda eşleşen dosyalar bir sonrakine geçer; böylece çoğu dosya hiç okunmaz. Sabit bağlantılar tek dosya sayılır.
/// Karma çakışması kopya sayılmaz: tam karma eşleşen dosyalar kaldırılmadan önce yeniden doğrulanır (<see cref="DuplicateRemover"/>).
/// </summary>
public sealed class DuplicateFinder(IDuplicateFileSystem fs)
{
    internal const int EdgeBytes = 64 * 1024;

    public DuplicateScanResult Find(IReadOnlyList<string> roots, long minimumSize, IProgress<string>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var bySize = new Dictionary<long, List<string>>();
        var scanned = 0;
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            progress?.Report(root);
            foreach (var file in fs.EnumerateFiles(root, ct))
            {
                scanned++;
                if (file.Size >= Math.Max(1, minimumSize) && seen.Add(file.Path))
                {
                    (bySize.TryGetValue(file.Size, out var list) ? list : bySize[file.Size] = []).Add(file.Path);
                }
            }
        }

        var unreadable = 0;
        var groups = new List<DuplicateGroup>();
        foreach (var (size, paths) in bySize.Where(static p => p.Value.Count > 1).OrderByDescending(static p => p.Key))
        {
            ct.ThrowIfCancellationRequested();
            var distinct = DropHardLinks(paths);
            if (distinct.Count < 2)
            {
                continue;
            }

            foreach (var partial in GroupBy(distinct, path => EdgeHash(path, size), ref unreadable))
            {
                // Küçük dosyada kenar karması zaten tüm içeriktir.
                var full = size <= 2L * EdgeBytes ? [partial] : GroupBy(partial, FullHash, ref unreadable);
                foreach (var same in full)
                {
                    progress?.Report(same[0]);
                    groups.Add(new DuplicateGroup(size, size <= 2L * EdgeBytes ? EdgeHash(same[0], size)! : FullHash(same[0])!, same));
                }
            }
        }

        return new DuplicateScanResult([.. groups.OrderByDescending(static g => g.Reclaimable)], scanned, unreadable);
    }

    /// <summary>Tam içerik karması; dosya okunamazsa <c>null</c>.</summary>
    public string? FullHash(string path)
    {
        try
        {
            using var stream = fs.OpenRead(path);
            var hash = new XxHash3();
            hash.Append(stream);
            return Hex(hash.GetCurrentHashAsUInt64());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private List<string> DropHardLinks(List<string> paths)
    {
        var keys = new HashSet<FileKey>();
        var result = new List<string>();
        foreach (var path in paths)
        {
            if (fs.GetKey(path) is not { } key || keys.Add(key))
            {
                result.Add(path);
            }
        }

        return result;
    }

    private string? EdgeHash(string path, long size)
    {
        try
        {
            using var stream = fs.OpenRead(path);
            var hash = new XxHash3();
            var buffer = new byte[EdgeBytes];
            hash.Append(buffer.AsSpan(0, stream.ReadAtLeast(buffer, (int)Math.Min(EdgeBytes, size), throwOnEndOfStream: false)));
            if (size > 2L * EdgeBytes)
            {
                stream.Seek(-EdgeBytes, SeekOrigin.End);
                hash.Append(buffer.AsSpan(0, stream.ReadAtLeast(buffer, EdgeBytes, throwOnEndOfStream: false)));
            }
            else if (size > EdgeBytes)
            {
                hash.Append(buffer.AsSpan(0, stream.ReadAtLeast(buffer, (int)(size - EdgeBytes), throwOnEndOfStream: false)));
            }

            return Hex(hash.GetCurrentHashAsUInt64());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static List<List<string>> GroupBy(List<string> paths, Func<string, string?> key, ref int unreadable)
    {
        var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            if (key(path) is not { } value)
            {
                unreadable++;
                continue;
            }

            (groups.TryGetValue(value, out var list) ? list : groups[value] = []).Add(path);
        }

        return [.. groups.Values.Where(static g => g.Count > 1)];
    }

    private static string Hex(ulong value) => value.ToString("x16", CultureInfo.InvariantCulture);
}
