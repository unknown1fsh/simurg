using System.IO.Enumeration;
using SsayCare.Client.Duplicates;

namespace SsayCare.Client.FileSweep;

public enum SweepMode
{
    /// <summary>En az belirtilen boyuttaki dosyalar.</summary>
    LargeFiles,

    /// <summary>Uygulamaların geride bıraktığı, en az 7 günlük geçici dosya türleri.</summary>
    JunkFiles,

    /// <summary>İçinde (alt klasörler dâhil) hiç dosya olmayan klasörler.</summary>
    EmptyFolders,

    /// <summary>Hedefi kesin olarak bulunmayan kısayollar.</summary>
    BrokenShortcuts,

    /// <summary>Adı aranan metni ya da joker deseni içeren dosyalar.</summary>
    ByName,
}

/// <param name="Detail">Kanıt: bozuk kısayolda eksik hedef; diğerlerinde <c>null</c>.</param>
public sealed record SweepItem(string Path, long Size, DateTime Modified, bool IsDirectory, string? Detail = null);

/// <param name="MinimumSize">Yalnızca <see cref="SweepMode.LargeFiles"/>.</param>
/// <param name="Name">Yalnızca <see cref="SweepMode.ByName"/>.</param>
public sealed record SweepQuery(SweepMode Mode, IReadOnlyList<string> Roots, long MinimumSize = 0, string? Name = null);

/// <summary>
/// Büyük dosya, geçici dosya türü, boş klasör, bozuk kısayol ve ada göre arama (ADR-0024 §4), kullanıcı yetkisiyle. Sistem ve
/// uygulama klasörlerine, reparse point'lere ve bulut yer tutucularına inilmez. Kaldırma yalnızca Geri Dönüşüm Kutusu'nadır
/// ve öğe hemen öncesinde yeniden doğrulanır.
/// </summary>
public sealed class FileSweeper(IReadOnlyList<string> protectedFolders, Func<string, string?> shortcutTarget, IRecycleBin recycleBin, TimeProvider time)
{
    public const int MaxItems = 2000;

    /// <summary><c>.bak</c>, <c>.old</c> ve <c>.log</c> bilinçli olarak yok: çoğu zaman kullanıcının kendi yedeğidir.</summary>
    internal static readonly string[] JunkPatterns = ["*.tmp", "*.temp", "*.chk", "*.gid", "*.dmp", "*.mdmp", "thumbs.db"];

    private static readonly TimeSpan JunkAge = TimeSpan.FromDays(7);

    /// <summary>FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS / _ON_OPEN: OneDrive "yalnızca çevrim içi" öğeleri.</summary>
    private const FileAttributes CloudOnly = (FileAttributes)0x00440000;

    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = FileAttributes.Offline | CloudOnly | FileAttributes.ReparsePoint,
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
    };

    public static FileSweeper ForThisUser() =>
        new(DefaultProtectedFolders(), ShellLink.TryGetTarget, new ShellRecycleBin(), TimeProvider.System);

    /// <summary>Masaüstü ve Başlat menüsü: bozuk kısayol araması klasör seçilmeden de buralara bakar.</summary>
    public static IReadOnlyList<string> ShortcutFolders() =>
        [.. new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs }.Select(Environment.GetFolderPath).Where(static p => p.Length > 0)];

    public static IReadOnlyList<string> DefaultProtectedFolders() =>
    [
        .. new[]
        {
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData,
        }.Select(Environment.GetFolderPath).Where(static p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>Korumalı bir klasör ya da onun altı kök olarak seçilemez.</summary>
    public bool IsAllowedRoot(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return !protectedFolders.Any(p => full.Equals(p, StringComparison.OrdinalIgnoreCase) || full.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>En büyükten başlayarak en çok <see cref="MaxItems"/> öğe.</summary>
    public IReadOnlyList<SweepItem> Scan(SweepQuery query, IProgress<string>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var found = new Dictionary<string, SweepItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in query.Roots.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
        {
            progress?.Report(root);
            if (query.Mode == SweepMode.EmptyFolders)
            {
                FindEmpty(new DirectoryInfo(root), isRoot: true, found, ct);
                continue;
            }

            foreach (var file in Files(root, ct))
            {
                if (Match(query, file) is { } item)
                {
                    found[item.Path] = item;
                }
            }
        }

        return [.. found.Values.OrderByDescending(static i => i.Size).ThenBy(static i => i.Path, StringComparer.CurrentCultureIgnoreCase).Take(MaxItems)];
    }

    /// <summary>Öğe taramadan beri değiştiyse ya da artık ölçüte uymuyorsa dokunulmaz.</summary>
    public RemoveOutcome Remove(SweepItem item, SweepMode mode)
    {
        ArgumentNullException.ThrowIfNull(item);
        var unchanged = item.IsDirectory
            ? Directory.Exists(item.Path) && IsEmptyTree(new DirectoryInfo(item.Path))
            : new FileInfo(item.Path) is { Exists: true } file && file.Length == item.Size && file.LastWriteTimeUtc == item.Modified
              && (mode != SweepMode.BrokenShortcuts || BrokenTarget(item.Path) is not null);
        return !unchanged ? RemoveOutcome.Changed : recycleBin.Recycle(item.Path) ? RemoveOutcome.Recycled : RemoveOutcome.NotRecycled;
    }

    private SweepItem? Match(SweepQuery query, FileInfo file)
    {
        var detail = default(string);
        var matches = query.Mode switch
        {
            SweepMode.LargeFiles => file.Length >= query.MinimumSize,
            SweepMode.JunkFiles => time.GetUtcNow() - file.LastWriteTimeUtc >= JunkAge && JunkPatterns.Any(p => FileSystemName.MatchesSimpleExpression(p, file.Name)),
            SweepMode.BrokenShortcuts => file.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) && (detail = BrokenTarget(file.FullName)) is not null,
            SweepMode.ByName => !string.IsNullOrWhiteSpace(query.Name) && NameMatches(query.Name.Trim(), file.Name),
            _ => false,
        };
        return matches ? new SweepItem(file.FullName, file.Length, file.LastWriteTimeUtc, false, detail) : null;
    }

    private static bool NameMatches(string text, string name) =>
        text.AsSpan().ContainsAny('*', '?')
            ? FileSystemName.MatchesSimpleExpression(text, name)
            : name.Contains(text, StringComparison.CurrentCultureIgnoreCase);

    private IEnumerable<FileInfo> Files(string root, CancellationToken ct)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            foreach (var entry in Entries(pending.Pop()))
            {
                if (entry is DirectoryInfo directory)
                {
                    if (!IsSkipped(directory))
                    {
                        pending.Push(directory);
                    }
                }
                else if (entry is FileInfo file && !file.Attributes.HasFlag(FileAttributes.System))
                {
                    yield return file;
                }
            }
        }
    }

    /// <summary>Klasör kaybolduysa ya da okunamıyorsa boş liste; taramayı düşürmez.</summary>
    private static List<FileSystemInfo> Entries(DirectoryInfo directory)
    {
        try
        {
            return [.. directory.EnumerateFileSystemInfos("*", Options)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Yalnızca en üstteki boş klasör listelenir. Kök, gizli ve nokta ile başlayan klasörler hiç önerilmez.</summary>
    private void FindEmpty(DirectoryInfo directory, bool isRoot, Dictionary<string, SweepItem> found, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!isRoot && !IsUserFolder(directory) && IsEmptyTree(directory))
        {
            found[directory.FullName] = new SweepItem(directory.FullName, 0, directory.LastWriteTimeUtc, true);
            return;
        }

        foreach (var child in Entries(directory).OfType<DirectoryInfo>().Where(d => !IsSkipped(d) && !IsTechnical(d)))
        {
            FindEmpty(child, isRoot: false, found, ct);
        }
    }

    /// <summary>Okunamayan, reparse point ya da bulut öğesi içeren ağaç boş sayılmaz: varsayılan atlama burada kullanılmaz.</summary>
    private static bool IsEmptyTree(DirectoryInfo directory)
    {
        try
        {
            return directory.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
                .All(static e => e is DirectoryInfo d && !d.Attributes.HasFlag(FileAttributes.ReparsePoint) && !IsTechnical(d) && IsEmptyTree(d));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool IsSkipped(DirectoryInfo directory) =>
        directory.Attributes.HasFlag(FileAttributes.System) || !IsAllowedRoot(directory.FullName);

    private static bool IsTechnical(DirectoryInfo directory) =>
        directory.Name.StartsWith('.') || directory.Attributes.HasFlag(FileAttributes.Hidden) || directory.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase);

    /// <summary>Masaüstü, Belgeler, Resimler gibi Windows'un bildiği klasörler boş olsa da kalır; profil klasörünün doğrudan altı da.</summary>
    private static bool IsUserFolder(DirectoryInfo directory)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return directory.Parent?.FullName.Equals(profile, StringComparison.OrdinalIgnoreCase) == true
            || Enum.GetValues<Environment.SpecialFolder>().Any(f => directory.FullName.Equals(Environment.GetFolderPath(f), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Hedef kesin yoksa yolu, aksi hâlde <c>null</c>. Çıkarılabilir/ağ sürücüsü, Windows ve WindowsApps hedefleri ile
    /// listelenemeyen klasörler "yok" kanıtı sayılmaz.
    /// </summary>
    private string? BrokenTarget(string shortcut)
    {
        if (shortcutTarget(shortcut) is not { Length: > 3 } target
            || !Path.IsPathFullyQualified(target)
            || target.StartsWith(@"\\", StringComparison.Ordinal)
            || target.Contains('%', StringComparison.Ordinal)
            || target.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase)
            || Path.Exists(target)
            || new DriveInfo(target[..1]) is not { DriveType: DriveType.Fixed, IsReady: true })
        {
            return null;
        }

        var parent = Path.GetDirectoryName(target);
        while (parent is not null && !Directory.Exists(parent))
        {
            parent = Path.GetDirectoryName(parent);
        }

        try
        {
            return parent is not null && Directory.EnumerateFileSystemEntries(parent).Any() ? target : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
