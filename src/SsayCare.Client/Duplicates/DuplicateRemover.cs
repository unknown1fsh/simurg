using System.IO.Enumeration;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SsayCare.Client.Interop;

namespace SsayCare.Client.Duplicates;

public enum RemoveOutcome
{
    /// <summary>Geri Dönüşüm Kutusu'na taşındı.</summary>
    Recycled,

    /// <summary>Tarama sonrası değişti, taşındı ya da silindi: dokunulmadı.</summary>
    Changed,

    /// <summary>Windows geri dönüşüm kutusuna taşıyamadı ya da kullanıcı kalıcı silme uyarısını reddetti.</summary>
    NotRecycled,
}

public sealed record RemoveResult(string Path, RemoveOutcome Outcome);

/// <summary>Windows'un Geri Dönüşüm Kutusu. Kalıcı silme yapmaz; yapamıyorsa <c>false</c> döner.</summary>
public interface IRecycleBin
{
    bool Recycle(string path);
}

/// <summary>
/// Kopyaları kaldırır (ADR-0020 §5). Her grupta en az bir dosya kalır: tümünü seçmek reddedilir. Kalacak dosyalardan biri
/// hâlâ aynı içerikte değilse grubun hiçbir dosyasına dokunulmaz. Kaldırılacak her dosya tam karmasıyla yeniden
/// doğrulanır. Kaldırma Geri Dönüşüm Kutusu'na yapılır; geri alma Windows'un kendi "Geri yükle" komutudur.
/// </summary>
public sealed class DuplicateRemover(DuplicateFinder finder, IRecycleBin recycleBin)
{
    public static DuplicateRemover ForThisUser()
    {
        var fs = new WindowsDuplicateFileSystem();
        return new(new DuplicateFinder(fs), new ShellRecycleBin());
    }

    public IReadOnlyList<RemoveResult> Remove(DuplicateGroup group, IReadOnlyCollection<string> selected)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(selected);
        var inGroup = new HashSet<string>(group.Paths, StringComparer.OrdinalIgnoreCase);
        var remove = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
        if (!remove.IsSubsetOf(inGroup))
        {
            throw new ArgumentException("Selection contains files outside the group.", nameof(selected));
        }

        var keepers = group.Paths.Where(p => !remove.Contains(p)).ToList();
        if (keepers.Count == 0)
        {
            throw new InvalidOperationException("At least one copy of each group must be kept.");
        }

        if (!keepers.Any(p => finder.FullHash(p) == group.Hash))
        {
            return [.. remove.Select(static p => new RemoveResult(p, RemoveOutcome.Changed))];
        }

        var results = new List<RemoveResult>();
        foreach (var path in group.Paths.Where(remove.Contains))
        {
            results.Add(finder.FullHash(path) != group.Hash
                ? new RemoveResult(path, RemoveOutcome.Changed)
                : new RemoveResult(path, recycleBin.Recycle(path) ? RemoveOutcome.Recycled : RemoveOutcome.NotRecycled));
        }

        return results;
    }
}

/// <summary>Gerçek dosya sistemi erişimi.</summary>
public sealed class WindowsDuplicateFileSystem : IDuplicateFileSystem
{
    /// <summary>FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS: OneDrive "yalnızca çevrim içi" dosyası; okumak indirir.</summary>
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = FileAttributes.System | FileAttributes.Offline | RecallOnDataAccess,
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        ReturnSpecialDirectories = false,
    };

    public IEnumerable<CandidateFile> EnumerateFiles(string root, CancellationToken ct)
    {
        var enumerable = new FileSystemEnumerable<CandidateFile>(root, static (ref FileSystemEntry e) => new CandidateFile(e.ToFullPath(), e.Length), Options)
        {
            ShouldIncludePredicate = static (ref FileSystemEntry e) => !e.IsDirectory && (e.Attributes & FileAttributes.ReparsePoint) == 0,
            ShouldRecursePredicate = static (ref FileSystemEntry e) => (e.Attributes & FileAttributes.ReparsePoint) == 0,
        };
        foreach (var file in enumerable)
        {
            ct.ThrowIfCancellationRequested();
            yield return file;
        }
    }

    public FileKey? GetKey(string path)
    {
        try
        {
            using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return NativeMethods.GetFileInformationByHandle(handle, out var info)
                ? new FileKey(info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public Stream OpenRead(string path) =>
        new FileStream(path, new FileStreamOptions { Access = FileAccess.Read, Share = FileShare.ReadWrite, Options = FileOptions.SequentialScan, BufferSize = 1 << 16 });
}

/// <summary>
/// <c>SHFileOperationW</c> ile Geri Dönüşüm Kutusu'na taşıma. <c>FOF_WANTNUKEWARNING</c>: dosya geri dönüşüm kutusuna
/// sığmıyorsa Windows kalıcı silmeden önce kullanıcıya sorar; hiçbir dosya sessizce kalıcı silinmez.
/// Trade-off: <c>IFileOperation</c> daha yeni API'dir ama COM tanımları gerektirir; bu tek çağrı aynı davranışı verir.
/// </summary>
public sealed partial class ShellRecycleBin : IRecycleBin
{
    private const uint FoDelete = 3;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;
    private const ushort FofWantNukeWarning = 0x4000;

    public unsafe bool Recycle(string path)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            return false;
        }

        // pFrom çift NUL ile biter.
        fixed (char* from = path + "\0\0")
        {
            var operation = new ShFileOpStruct
            {
                Func = FoDelete,
                From = from,
                Flags = FofAllowUndo | FofNoConfirmation | FofSilent | FofNoErrorUi | FofWantNukeWarning,
            };
            return SHFileOperationW(ref operation) == 0 && operation.AnyOperationsAborted == 0 && !Path.Exists(path);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ShFileOpStruct
    {
        public IntPtr Hwnd;
        public uint Func;
        public char* From;
        public char* To;
        public ushort Flags;
        public int AnyOperationsAborted;
        public IntPtr NameMappings;
        public char* ProgressTitle;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHFileOperationW(ref ShFileOpStruct operation);
}
