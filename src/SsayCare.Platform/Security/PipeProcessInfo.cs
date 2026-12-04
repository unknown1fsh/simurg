using System.IO.Pipes;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace SsayCare.Platform.Security;

public static class PipeProcessInfo
{
    public static int GetClientProcessId(NamedPipeServerStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        return PInvoke.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid)
            ? (int)pid
            : throw new IOException("GetNamedPipeClientProcessId failed.");
    }

    public static int GetServerProcessId(NamedPipeClientStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        return PInvoke.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid)
            ? (int)pid
            : throw new IOException("GetNamedPipeServerProcessId failed.");
    }

    public static string? GetProcessImagePath(int processId)
    {
        var handle = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)processId);
        if (handle.IsNull)
        {
            return null;
        }

        try
        {
            using var safe = new Microsoft.Win32.SafeHandles.SafeProcessHandle(handle, ownsHandle: false);
            Span<char> buffer = stackalloc char[1024];
            var size = (uint)buffer.Length;
            return PInvoke.QueryFullProcessImageName(safe, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, buffer, ref size)
                ? new string(buffer[..(int)size])
                : null;
        }
        finally
        {
            PInvoke.CloseHandle(handle);
        }
    }
}
