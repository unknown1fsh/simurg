using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SsayCare.Core.Ports;
using SsayCare.Core.Safety;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace SsayCare.Platform.FileSystem;

/// <summary>
/// Handle tabanlı yıkıcı dosya işlemleri (ADR-0007):
/// politika → handle (<c>FILE_FLAG_OPEN_REPARSE_POINT</c>) → handle üzerinden yeniden doğrulama → handle ile sil/taşı.
/// Kontrol ile işlem arasında yolun junction ile değiştirilmesi (TOCTOU) böylece etkisiz kalır.
/// </summary>
public sealed class SecureFileOps : ISecureFileOps
{
    private const uint Delete = 0x00010000;
    private const uint Synchronize = 0x00100000;
    private const uint FileReadAttributes = 0x0080;
    private const uint FileListDirectory = 0x0001;
    private const uint FileAddFile = 0x0002;

    // Bulut yer tutucusu öznitelikleri (OneDrive Files On-Demand): dokunmak indirme tetikler.
    private const uint RecallAttributes = 0x00040000 | 0x00400000 | 0x00001000;

    public FileOpResult DeleteFile(string path, PathAuthorization authorization)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        using var opened = OpenVerified(path, authorization, expectDirectory: false);
        if (opened.Failure is { } failure)
        {
            return failure;
        }

        return Dispose(opened.Handle!, opened.CanonicalPath);
    }

    public FileOpResult DeleteEmptyDirectory(string path, PathAuthorization authorization)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        using var opened = OpenVerified(path, authorization, expectDirectory: true);
        if (opened.Failure is { } failure)
        {
            return failure;
        }

        return Dispose(opened.Handle!, opened.CanonicalPath);
    }

    public FileOpResult MoveFile(string sourcePath, string destinationPath, PathAuthorization sourceAuthorization)
    {
        ArgumentNullException.ThrowIfNull(sourceAuthorization);
        ArgumentException.ThrowIfNullOrEmpty(destinationPath);
        if (!Path.IsPathFullyQualified(destinationPath))
        {
            return new FileOpResult(FileOpStatus.Failed, destinationPath, Detail: "Destination must be fully qualified.");
        }

        using var opened = OpenVerified(sourcePath, sourceAuthorization, expectDirectory: false);
        if (opened.Failure is { } failure)
        {
            return failure;
        }

        return Rename(opened.Handle!, opened.CanonicalPath, Path.GetFullPath(destinationPath));
    }

    public FileOpResult MoveOwnedFileInto(string ownedSourcePath, string destinationDirectory, string fileName, PathAuthorization destinationAuthorization)
    {
        ArgumentNullException.ThrowIfNull(destinationAuthorization);
        ArgumentException.ThrowIfNullOrEmpty(ownedSourcePath);
        ArgumentException.ThrowIfNullOrEmpty(destinationDirectory);
        if (string.IsNullOrEmpty(fileName) || fileName is "." or ".." || fileName.IndexOfAny(['\\', '/', ':']) >= 0)
        {
            return new FileOpResult(FileOpStatus.Failed, fileName, Detail: "Invalid file name.");
        }

        var target = destinationAuthorization.Check(Path.Combine(destinationDirectory, fileName));
        if (!target.Allowed)
        {
            return new FileOpResult(FileOpStatus.DeniedByPolicy, destinationDirectory, Detail: target.Reason.ToString());
        }

        using var source = OpenNoFollow(Path.GetFullPath(ownedSourcePath), Delete | Synchronize | FileReadAttributes, out var sourceError);
        if (source is null)
        {
            return FromWin32(sourceError, ownedSourcePath);
        }

        var sourceAttributes = GetAttributes(source) ?? 0;
        if ((sourceAttributes & ((uint)FileAttributes.ReparsePoint | (uint)FileAttributes.Directory)) != 0)
        {
            return new FileOpResult(FileOpStatus.ReparsePoint, ownedSourcePath, Detail: "Owned source must be a regular file.");
        }

        var expectedDirectory = Path.GetDirectoryName(target.CanonicalPath)!;
        // FILE_SHARE_DELETE verilmez: handle açıkken dizin (ve üst dizinleri) yeniden adlandırılamaz/silinemez,
        // dolayısıyla doğrulamadan sonra junction ile değiştirilemez. (SetFileInformationByHandle RootDirectory kabul etmiyor.)
        using var directory = OpenNoFollow(expectedDirectory, FileListDirectory | FileAddFile | Synchronize | FileReadAttributes, out var directoryError, allowConcurrentDelete: false);
        if (directory is null)
        {
            return FromWin32(directoryError, expectedDirectory);
        }

        var directoryAttributes = GetAttributes(directory) ?? 0;
        if ((directoryAttributes & (uint)FileAttributes.ReparsePoint) != 0 || (directoryAttributes & (uint)FileAttributes.Directory) == 0)
        {
            return new FileOpResult(FileOpStatus.ReparsePoint, expectedDirectory);
        }

        // Dizin handle'ının gerçek yolu beklenen yolla aynı olmalı: üst dizinlerden biri junction ile değiştirilmişse burada yakalanır.
        var finalDirectory = GetFinalPath(directory);
        if (finalDirectory is null || !string.Equals(finalDirectory.TrimEnd('\\'), expectedDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            return new FileOpResult(FileOpStatus.DeniedByPolicy, expectedDirectory, Detail: $"Directory resolves to '{finalDirectory}'.");
        }

        return Rename(source, ownedSourcePath, Path.Combine(finalDirectory, fileName));
    }

    internal static SafeFileHandle? OpenDirectoryPinned(string path) =>
        OpenNoFollow(path, FileListDirectory | Synchronize | FileReadAttributes, out _, allowConcurrentDelete: false);

    private static SafeFileHandle? OpenNoFollow(string path, uint access, out int error, bool allowConcurrentDelete = true)
    {
        var share = FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE;
        if (allowConcurrentDelete)
        {
            share |= FILE_SHARE_MODE.FILE_SHARE_DELETE;
        }

        var handle = PInvoke.CreateFile(
            ToExtendedPath(path),
            access,
            share,
            null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS,
            null);
        if (handle.IsInvalid)
        {
            error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            return null;
        }

        error = 0;
        return handle;
    }

    private static OpenResult OpenVerified(string path, PathAuthorization authorization, bool expectDirectory)
    {
        var decision = authorization.Check(path);
        if (!decision.Allowed)
        {
            return OpenResult.Fail(new FileOpResult(FileOpStatus.DeniedByPolicy, path, Detail: decision.Reason.ToString()));
        }

        var handle = PInvoke.CreateFile(
            ToExtendedPath(decision.CanonicalPath),
            Delete | Synchronize | FileReadAttributes,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
            null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS,
            null);

        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            return OpenResult.Fail(FromWin32(error, decision.CanonicalPath));
        }

        var attributes = GetAttributes(handle);
        if (attributes is null)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            return OpenResult.Fail(FromWin32(error, decision.CanonicalPath));
        }

        var attrs = attributes.Value;
        if ((attrs & (uint)FileAttributes.ReparsePoint) != 0)
        {
            handle.Dispose();
            return OpenResult.Fail(new FileOpResult(FileOpStatus.ReparsePoint, decision.CanonicalPath));
        }

        if ((attrs & RecallAttributes) != 0)
        {
            handle.Dispose();
            return OpenResult.Fail(new FileOpResult(FileOpStatus.CloudPlaceholder, decision.CanonicalPath));
        }

        var isDirectory = (attrs & (uint)FileAttributes.Directory) != 0;
        if (isDirectory != expectDirectory)
        {
            handle.Dispose();
            return OpenResult.Fail(new FileOpResult(FileOpStatus.Failed, decision.CanonicalPath, Detail: isDirectory ? "Is a directory." : "Is not a directory."));
        }

        // Handle'ın gerçekten işaret ettiği yol yeniden doğrulanır (üst dizinlerden biri junction olsa bile).
        var finalPath = GetFinalPath(handle);
        if (finalPath is null)
        {
            handle.Dispose();
            return OpenResult.Fail(new FileOpResult(FileOpStatus.Failed, decision.CanonicalPath, Detail: "Final path could not be resolved."));
        }

        var recheck = authorization.Check(finalPath);
        if (!recheck.Allowed)
        {
            handle.Dispose();
            return OpenResult.Fail(new FileOpResult(FileOpStatus.DeniedByPolicy, finalPath, Detail: $"Final path {recheck.Reason}"));
        }

        return new OpenResult(handle, recheck.CanonicalPath, null);
    }

    private static unsafe FileOpResult Dispose(SafeFileHandle handle, string path)
    {
        var info = new FILE_DISPOSITION_INFO_EX
        {
            Flags = FILE_DISPOSITION_INFO_EX_FLAGS.FILE_DISPOSITION_FLAG_DELETE |
                    FILE_DISPOSITION_INFO_EX_FLAGS.FILE_DISPOSITION_FLAG_POSIX_SEMANTICS |
                    FILE_DISPOSITION_INFO_EX_FLAGS.FILE_DISPOSITION_FLAG_IGNORE_READONLY_ATTRIBUTE,
        };

        if (PInvoke.SetFileInformationByHandle(handle, FILE_INFO_BY_HANDLE_CLASS.FileDispositionInfoEx, new ReadOnlySpan<byte>(&info, sizeof(FILE_DISPOSITION_INFO_EX))))
        {
            return new FileOpResult(FileOpStatus.Success, path);
        }

        var error = Marshal.GetLastPInvokeError();
        if (error is (int)WIN32_ERROR.ERROR_INVALID_PARAMETER or (int)WIN32_ERROR.ERROR_NOT_SUPPORTED)
        {
            // FAT/exFAT gibi POSIX semantiği olmayan dosya sistemleri: klasik silme bayrağı.
            var legacy = new FILE_DISPOSITION_INFO { DeleteFile = true };
            if (PInvoke.SetFileInformationByHandle(handle, FILE_INFO_BY_HANDLE_CLASS.FileDispositionInfo, new ReadOnlySpan<byte>(&legacy, sizeof(FILE_DISPOSITION_INFO))))
            {
                return new FileOpResult(FileOpStatus.Success, path);
            }

            error = Marshal.GetLastPInvokeError();
        }

        return FromWin32(error, path);
    }

    private static unsafe FileOpResult Rename(SafeFileHandle handle, string source, string destination)
    {
        var target = ToExtendedPath(destination);
        var size = FILE_RENAME_INFO.SizeOf(target.Length + 1);
        var buffer = new byte[size];
        fixed (byte* p = buffer)
        {
            var info = (FILE_RENAME_INFO*)p;
            info->Flags = PInvoke.FILE_RENAME_FLAG_POSIX_SEMANTICS; // REPLACE_IF_EXISTS yok: hedef asla ezilmez.
            info->RootDirectory = HANDLE.Null;
            info->FileNameLength = (uint)(target.Length * sizeof(char));
            var name = info->FileName.AsSpan(target.Length + 1);
            target.AsSpan().CopyTo(name);
            name[target.Length] = '\0';
        }

        if (PInvoke.SetFileInformationByHandle(handle, FILE_INFO_BY_HANDLE_CLASS.FileRenameInfoEx, buffer))
        {
            return new FileOpResult(FileOpStatus.Success, source);
        }

        var error = Marshal.GetLastPInvokeError();
        if (error is (int)WIN32_ERROR.ERROR_INVALID_PARAMETER or (int)WIN32_ERROR.ERROR_NOT_SUPPORTED)
        {
            fixed (byte* p = buffer)
            {
                ((FILE_RENAME_INFO*)p)->Flags = 0; // ReplaceIfExists = FALSE
            }

            if (PInvoke.SetFileInformationByHandle(handle, FILE_INFO_BY_HANDLE_CLASS.FileRenameInfo, buffer))
            {
                return new FileOpResult(FileOpStatus.Success, source);
            }

            error = Marshal.GetLastPInvokeError();
        }

        return FromWin32(error, source);
    }

    private static unsafe uint? GetAttributes(SafeFileHandle handle)
    {
        FILE_ATTRIBUTE_TAG_INFO info;
        return PInvoke.GetFileInformationByHandleEx(handle, FILE_INFO_BY_HANDLE_CLASS.FileAttributeTagInfo, new Span<byte>(&info, sizeof(FILE_ATTRIBUTE_TAG_INFO)))
            ? info.FileAttributes
            : null;
    }

    internal static string? GetFinalPath(SafeFileHandle handle)
    {
        Span<char> buffer = stackalloc char[1024];
        var length = PInvoke.GetFinalPathNameByHandle(handle, buffer, GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED);
        if (length == 0)
        {
            return null;
        }

        string raw;
        if (length > buffer.Length)
        {
            var heap = new char[length];
            length = PInvoke.GetFinalPathNameByHandle(handle, heap, GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED);
            if (length == 0 || length > heap.Length)
            {
                return null;
            }

            raw = new string(heap, 0, (int)length);
        }
        else
        {
            raw = new string(buffer[..(int)length]);
        }

        return raw.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + raw[8..]
            : raw.StartsWith(@"\\?\", StringComparison.Ordinal) ? raw[4..]
            : raw;
    }

    private static string ToExtendedPath(string path) =>
        path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : @"\\?\" + path;

    private static FileOpResult FromWin32(int error, string path) => (WIN32_ERROR)error switch
    {
        WIN32_ERROR.ERROR_FILE_NOT_FOUND or WIN32_ERROR.ERROR_PATH_NOT_FOUND => new(FileOpStatus.NotFound, path, error),
        WIN32_ERROR.ERROR_SHARING_VIOLATION or WIN32_ERROR.ERROR_LOCK_VIOLATION => new(FileOpStatus.Locked, path, error),
        WIN32_ERROR.ERROR_ACCESS_DENIED => new(FileOpStatus.AccessDenied, path, error),
        WIN32_ERROR.ERROR_ALREADY_EXISTS or WIN32_ERROR.ERROR_FILE_EXISTS => new(FileOpStatus.DestinationExists, path, error),
        _ => new(FileOpStatus.Failed, path, error, Marshal.GetPInvokeErrorMessage(error)),
    };

    private readonly record struct OpenResult(SafeFileHandle? Handle, string CanonicalPath, FileOpResult? Failure) : IDisposable
    {
        public static OpenResult Fail(FileOpResult failure) => new(null, failure.Path, failure);

        public void Dispose() => Handle?.Dispose();
    }
}
