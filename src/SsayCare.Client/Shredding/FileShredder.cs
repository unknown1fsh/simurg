using System.Security.Cryptography;

namespace SsayCare.Client.Shredding;

/// <summary>
/// Dosya parçalayıcı (ADR-0019 §7). Kullanıcının kendi yetkisiyle, istemci sürecinde çalışır: Engine'e serbest yol
/// verilmez (CLAUDE.md §4.1), kullanıcı zaten silebildiği dosyadan fazlasına dokunamaz. Geri alınamaz: karantina yoktur,
/// onayı UI alır.
/// <para>
/// Reddedilenler: ağ yolları, klasörler, yeniden ayrıştırma noktaları, bulut dosyaları (yer tutucuyu indirmemek ve buluttaki
/// sürümleri silindi sanmamak için), sistem klasörleri, birden çok sabit bağlantısı olan dosyalar ve üzerine yazmanın yerinde
/// yapılmadığı sıkıştırılmış/seyrek dosyalar.
/// </para>
/// <para>
/// Dürüst sınır: SSD'de aşınma dengeleme yüzünden üzerine yazılan blokların eski kopyaları kalabilir; NTFS günlüğü, gölge
/// kopyalar ve küme artığı da kapsam dışıdır. UI bunu söyler ve SSD için BitLocker / üretici Secure Erase önerir.
/// </para>
/// </summary>
public sealed class FileShredder(IShredFileSystem files, IReadOnlyList<string> protectedRoots)
{
    internal const int ChunkSize = 1024 * 1024;

    /// <summary>Bulut sağlayıcılarının (OneDrive vb.) yer tutucu ve sabitleme öznitelikleri.</summary>
    private const FileAttributes CloudAttributes =
        FileAttributes.Offline
        | (FileAttributes)0x00040000 // RECALL_ON_OPEN
        | (FileAttributes)0x00080000 // PINNED
        | (FileAttributes)0x00100000 // UNPINNED
        | (FileAttributes)0x00400000; // RECALL_ON_DATA_ACCESS

    public static IReadOnlyList<string> DefaultProtectedRoots() =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
    ];

    public static int PassCount(ShredMethod method) => method == ShredMethod.ThreePass ? 3 : 1;

    public Task<IReadOnlyList<ShredFileResult>> ShredAsync(IReadOnlyList<string> paths, ShredMethod method, IProgress<ShredProgress>? progress, CancellationToken ct) =>
        Task.Run(() => Shred(paths, method, progress, ct), CancellationToken.None);

    public IReadOnlyList<ShredFileResult> Shred(IReadOnlyList<string> paths, ShredMethod method, IProgress<ShredProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var results = new List<ShredFileResult>(paths.Count);
        for (var i = 0; i < paths.Count; i++)
        {
            if (ct.IsCancellationRequested)
            {
                results.Add(new ShredFileResult(paths[i], ShredOutcome.Cancelled));
                continue;
            }

            results.Add(ShredOne(paths[i], method, i, paths.Count, progress, ct));
        }

        return results;
    }

    private ShredFileResult ShredOne(string path, ShredMethod method, int index, int count, IProgress<ShredProgress>? progress, CancellationToken ct)
    {
        if (CheckPath(path) is { } pathRefusal)
        {
            return Refused(path, pathRefusal);
        }

        if (files.GetAttributes(path) is not { } attributes)
        {
            return Refused(path, ShredRefusal.NotFound);
        }

        if (CheckAttributes(attributes) is { } attributeRefusal)
        {
            return Refused(path, attributeRefusal);
        }

        IShredTarget target;
        try
        {
            target = files.Open(path);
        }
        catch (FileNotFoundException)
        {
            return Refused(path, ShredRefusal.NotFound);
        }
        catch (UnauthorizedAccessException)
        {
            return Refused(path, ShredRefusal.AccessDenied);
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            return Refused(path, ShredRefusal.InUse);
        }
        catch (IOException ex)
        {
            return new ShredFileResult(path, ShredOutcome.Failed, Error: ex.Message);
        }

        using (target)
        {
            // Açılıştan sonra tanıtıcı üzerinden yeniden denetlenir: yol bu arada değiştirilmiş olabilir.
            var refusal = CheckAttributes(target.Attributes)
                ?? (target.LinkCount > 1 ? ShredRefusal.HardLinked : (ShredRefusal?)null)
                ?? CheckPath(target.FinalPath);
            if (refusal is { } r)
            {
                return Refused(path, r);
            }

            try
            {
                Overwrite(target, method, path, index, count, progress, ct);
                target.Truncate();
                target.Flush();
                target.Rename(RandomNumberGenerator.GetHexString(16, lowercase: true));
                target.DeleteOnClose();
            }
            catch (OperationCanceledException)
            {
                return new ShredFileResult(path, ShredOutcome.Cancelled);
            }
            catch (IOException ex)
            {
                return new ShredFileResult(path, ShredOutcome.Failed, Error: ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                return new ShredFileResult(path, ShredOutcome.Failed, Error: ex.Message);
            }
        }

        return new ShredFileResult(path, ShredOutcome.Shredded);
    }

    private static void Overwrite(IShredTarget target, ShredMethod method, string path, int index, int count, IProgress<ShredProgress>? progress, CancellationToken ct)
    {
        var length = target.Length;
        var passes = PassCount(method);
        var buffer = new byte[(int)Math.Min(ChunkSize, Math.Max(length, 1))];
        for (var pass = 0; pass < passes; pass++)
        {
            progress?.Report(new ShredProgress(path, index, count, pass + 1, passes));
            var pattern = method == ShredMethod.ThreePass && pass < 2 ? (byte?)(pass == 0 ? 0x00 : 0xFF) : null;
            if (pattern is { } fill)
            {
                Array.Fill(buffer, fill);
            }

            for (long offset = 0; offset < length; offset += buffer.Length)
            {
                ct.ThrowIfCancellationRequested();
                var size = (int)Math.Min(buffer.Length, length - offset);
                if (pattern is null)
                {
                    RandomNumberGenerator.Fill(buffer.AsSpan(0, size));
                }

                target.Write(buffer.AsSpan(0, size), offset);
            }

            target.Flush();
        }
    }

    private ShredRefusal? CheckPath(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return ShredRefusal.NetworkPath;
        }

        if (!Path.IsPathFullyQualified(path))
        {
            return ShredRefusal.NotAbsolute;
        }

        var full = Path.GetFullPath(path);
        return protectedRoots.Any(root => IsUnder(full, root)) ? ShredRefusal.Protected : null;
    }

    private static ShredRefusal? CheckAttributes(FileAttributes attributes) =>
        attributes switch
        {
            _ when attributes.HasFlag(FileAttributes.Directory) => ShredRefusal.Directory,
            _ when attributes.HasFlag(FileAttributes.ReparsePoint) => ShredRefusal.ReparsePoint,
            _ when (attributes & CloudAttributes) != 0 => ShredRefusal.CloudFile,
            _ when attributes.HasFlag(FileAttributes.System) => ShredRefusal.Protected,
            _ when (attributes & (FileAttributes.Compressed | FileAttributes.SparseFile)) != 0 => ShredRefusal.NotInPlace,
            _ when attributes.HasFlag(FileAttributes.ReadOnly) => ShredRefusal.ReadOnly,
            _ => null,
        };

    private static bool IsUnder(string path, string root)
    {
        if (string.IsNullOrEmpty(root))
        {
            return false;
        }

        var trimmed = root.TrimEnd('\\');
        return path.Equals(trimmed, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(trimmed + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>ERROR_SHARING_VIOLATION (32) / ERROR_LOCK_VIOLATION (33).</summary>
    private static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is 32 or 33;

    private static ShredFileResult Refused(string path, ShredRefusal refusal) => new(path, ShredOutcome.Refused, refusal);
}
