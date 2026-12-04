using System.Diagnostics;
using System.IO.Enumeration;

namespace SsayCare.Client.DiskMap;

/// <summary>Bir klasör girdisi. <see cref="Size"/> dosyanın mantıksal boyutudur.</summary>
public readonly record struct DiskEntry(string Name, bool IsDirectory, long Size, bool IsReparsePoint);

/// <summary>Tek bir klasörün doğrudan girdileri. Erişilemeyen klasör <c>null</c> döner.</summary>
public interface IDirectoryLister
{
    IReadOnlyList<DiskEntry>? List(string directory);
}

/// <summary>Disk haritasındaki klasör. Alt klasörler boyuta göre azalan sıradadır.</summary>
public sealed class DiskNode(string name, string path)
{
    public string Name { get; } = name;

    public string Path { get; } = path;

    /// <summary>Bu klasör ve altındaki tüm dosyaların toplamı.</summary>
    public long Size { get; internal set; }

    /// <summary>Doğrudan bu klasördeki dosyaların toplamı (treemap'te "dosyalar" kutusu).</summary>
    public long OwnFilesSize { get; internal set; }

    public long FileCount { get; internal set; }

    public IReadOnlyList<DiskNode> Children { get; internal set; } = [];
}

public sealed record LargeFile(string Path, long Size);

/// <param name="Inaccessible">İzin olmadığı için okunamayan klasör sayısı.</param>
/// <param name="SkippedLinks">İzlenmeyen reparse point (junction, symlink, bulut yer tutucusu klasörü) sayısı.</param>
public sealed record DiskScanResult(DiskNode Root, IReadOnlyList<LargeFile> LargestFiles, int Inaccessible, int SkippedLinks, TimeSpan Duration);

/// <summary>
/// Disk haritası taraması (ADR-0020 §5). Kullanıcı yetkisiyle klasik tarama; üst düzey klasörler paralel. Reparse point
/// izlenmez (junction yüzünden aynı veri iki kez sayılmaz, başka diske geçilmez). Süre ölçülür ve sonuçla döner.
/// </summary>
public sealed class DiskScanner(IDirectoryLister lister)
{
    public const int LargestFileCount = 1000;

    public static DiskScanner ForThisUser() => new(new FileSystemDirectoryLister());

    public DiskScanResult Scan(string root, IProgress<string>? progress, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        var stopwatch = Stopwatch.StartNew();
        var state = new ScanState();
        var node = new DiskNode(root, root);
        var entries = lister.List(root);
        if (entries is null)
        {
            state.Inaccessible++;
        }
        else
        {
            var children = Fill(node, entries, state);
            Parallel.ForEach(
                children,
                new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount },
                child =>
                {
                    progress?.Report(child.Path);
                    ScanTree(child, state, ct);
                });
            Finish(node, children);
        }

        stopwatch.Stop();
        var largest = state.Files.OrderByDescending(static f => f.Size).Take(LargestFileCount).ToList();
        return new DiskScanResult(node, largest, state.Inaccessible, state.SkippedLinks, stopwatch.Elapsed);
    }

    private void ScanTree(DiskNode node, ScanState state, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var entries = lister.List(node.Path);
        if (entries is null)
        {
            Interlocked.Increment(ref state.Inaccessible);
            return;
        }

        var children = Fill(node, entries, state);
        foreach (var child in children)
        {
            ScanTree(child, state, ct);
        }

        Finish(node, children);
    }

    private static List<DiskNode> Fill(DiskNode node, IReadOnlyList<DiskEntry> entries, ScanState state)
    {
        var children = new List<DiskNode>();
        foreach (var entry in entries)
        {
            var path = System.IO.Path.Combine(node.Path, entry.Name);
            if (entry.IsReparsePoint && entry.IsDirectory)
            {
                Interlocked.Increment(ref state.SkippedLinks);
            }
            else if (entry.IsDirectory)
            {
                children.Add(new DiskNode(entry.Name, path));
            }
            else
            {
                node.OwnFilesSize += entry.Size;
                node.FileCount++;
                state.AddFile(new LargeFile(path, entry.Size));
            }
        }

        return children;
    }

    private static void Finish(DiskNode node, List<DiskNode> children)
    {
        node.Size = node.OwnFilesSize + children.Sum(static c => c.Size);
        node.FileCount += children.Sum(static c => c.FileCount);
        node.Children = [.. children.OrderByDescending(static c => c.Size)];
    }

    private sealed class ScanState
    {
        public int Inaccessible;
        public int SkippedLinks;
        private readonly Lock _gate = new();
        private readonly PriorityQueue<LargeFile, long> _largest = new();
        private long _threshold = -1;

        public IEnumerable<LargeFile> Files => _largest.UnorderedItems.Select(static i => i.Element);

        /// <summary>En büyük <see cref="LargestFileCount"/> dosya (min-yığın). Eşiğin altındakiler kilitsiz elenir.</summary>
        public void AddFile(LargeFile file)
        {
            if (file.Size <= Volatile.Read(ref _threshold))
            {
                return;
            }

            lock (_gate)
            {
                if (_largest.Count < LargestFileCount)
                {
                    _largest.Enqueue(file, file.Size);
                }
                else if (file.Size > _largest.Peek().Size)
                {
                    _largest.DequeueEnqueue(file, file.Size);
                }

                if (_largest.Count == LargestFileCount)
                {
                    Volatile.Write(ref _threshold, _largest.Peek().Size);
                }
            }
        }
    }
}

/// <summary>
/// .NET'in dizin numaralandırıcısı (altta NtQueryDirectoryFile, büyük arabellek). Erişilemeyen klasör <c>null</c>,
/// kilitli/kaybolan girdi atlanır.
/// </summary>
public sealed class FileSystemDirectoryLister : IDirectoryLister
{
    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        BufferSize = 64 * 1024,
    };

    public IReadOnlyList<DiskEntry>? List(string directory)
    {
        try
        {
            var enumerable = new FileSystemEnumerable<DiskEntry>(
                directory,
                static (ref FileSystemEntry e) => new DiskEntry(
                    e.FileName.ToString(),
                    e.IsDirectory,
                    e.IsDirectory ? 0 : e.Length,
                    (e.Attributes & FileAttributes.ReparsePoint) != 0),
                Options);
            return [.. enumerable];
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
