using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SsayCare.Client.Shredding;

/// <summary>Win32 tanıtıcısı üzerinden parçalayıcı erişimi. Yazma doğrudan diske gider (FILE_FLAG_WRITE_THROUGH).</summary>
public sealed partial class WindowsShredFileSystem : IShredFileSystem
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint Delete = 0x00010000;
    private const uint OpenExisting = 3;
    private const uint FlagOpenReparsePoint = 0x00200000;
    private const uint FlagWriteThrough = 0x80000000;
    private const uint InvalidAttributes = 0xFFFFFFFF;

    public FileAttributes? GetAttributes(string path)
    {
        // GetFileAttributesW bağlantıyı izlemez ve bulut yer tutucusunu indirmez.
        var attributes = GetFileAttributesW(path);
        return attributes == InvalidAttributes ? null : (FileAttributes)attributes;
    }

    public IShredTarget Open(string path)
    {
        var handle = CreateFileW(path, GenericRead | GenericWrite | Delete, 0, IntPtr.Zero, OpenExisting, FlagOpenReparsePoint | FlagWriteThrough, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw error switch
            {
                2 or 3 => new FileNotFoundException(null, path),
                5 => new UnauthorizedAccessException(new Win32Exception(error).Message),
                _ => new IOException(new Win32Exception(error).Message, unchecked((int)0x80070000) | error),
            };
        }

        try
        {
            return new Target(handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private sealed class Target : IShredTarget
    {
        private const int FileRenameInfo = 3;
        private const int FileDispositionInfo = 4;
        private const int FileEndOfFileInfo = 6;

        private readonly SafeFileHandle _handle;

        public Target(SafeFileHandle handle)
        {
            _handle = handle;
            if (!GetFileInformationByHandle(handle, out var info))
            {
                throw Error();
            }

            Attributes = (FileAttributes)info.FileAttributes;
            LinkCount = info.NumberOfLinks;
            Length = ((long)info.FileSizeHigh << 32) | info.FileSizeLow;
            FinalPath = ReadFinalPath(handle);
        }

        public string FinalPath { get; private set; }

        public FileAttributes Attributes { get; }

        public uint LinkCount { get; }

        public long Length { get; }

        public void Write(ReadOnlySpan<byte> data, long offset) => RandomAccess.Write(_handle, data, offset);

        public void Flush()
        {
            if (!FlushFileBuffers(_handle))
            {
                throw Error();
            }
        }

        public unsafe void Truncate()
        {
            long end = 0;
            if (!SetFileInformationByHandle(_handle, FileEndOfFileInfo, &end, sizeof(long)))
            {
                throw Error();
            }
        }

        /// <summary>FILE_RENAME_INFO: bayrak/boolean, hizalama, RootDirectory tanıtıcısı, ad uzunluğu, ad.</summary>
        public unsafe void Rename(string newName)
        {
            var target = Path.Combine(Path.GetDirectoryName(FinalPath)!, newName);
            var nameOffset = (2 * IntPtr.Size) + sizeof(uint);
            var size = nameOffset + ((target.Length + 1) * sizeof(char));
            var buffer = new byte[size];
            fixed (byte* p = buffer)
            {
                *(uint*)(p + (2 * IntPtr.Size)) = (uint)(target.Length * sizeof(char));
                target.AsSpan().CopyTo(new Span<char>(p + nameOffset, target.Length));
                if (!SetFileInformationByHandle(_handle, FileRenameInfo, p, (uint)size))
                {
                    throw Error();
                }
            }

            FinalPath = target;
        }

        public unsafe void DeleteOnClose()
        {
            byte delete = 1;
            if (!SetFileInformationByHandle(_handle, FileDispositionInfo, &delete, sizeof(byte)))
            {
                throw Error();
            }
        }

        public void Dispose() => _handle.Dispose();

        private static unsafe string ReadFinalPath(SafeFileHandle handle)
        {
            var buffer = new char[1024];
            fixed (char* p = buffer)
            {
                var length = GetFinalPathNameByHandleW(handle, p, (uint)buffer.Length, 0);
                if (length == 0 || length >= buffer.Length)
                {
                    throw Error();
                }

                var path = new string(buffer, 0, (int)length);
                return path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)
                    ? @"\\" + path[8..]
                    : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
            }
        }

        private static IOException Error()
        {
            var error = Marshal.GetLastPInvokeError();
            return new IOException(new Win32Exception(error).Message, unchecked((int)0x80070000) | error);
        }
    }

    /// <summary>FILETIME alanları iki DWORD'dür (4 bayt hizalı): long kullanıldığı için Pack = 4 gerekir.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileAttributesW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint GetFileAttributesW(string path);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation info);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlushFileBuffers(SafeFileHandle handle);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, void* info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static unsafe partial uint GetFinalPathNameByHandleW(SafeFileHandle handle, char* buffer, uint size, uint flags);
}
