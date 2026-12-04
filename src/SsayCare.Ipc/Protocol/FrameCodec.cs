using System.Buffers.Binary;

namespace SsayCare.Ipc.Protocol;

public sealed class IpcProtocolException(string message) : Exception(message);

/// <summary>Çerçeve: <c>[uint32 LE uzunluk][UTF-8 JSON]</c>. Sınırı aşan çerçeve bağlantıyı sonlandırır (ADR-0004).</summary>
public static class FrameCodec
{
    public const int MaxFrameBytes = 4 * 1024 * 1024;

    public static async Task WriteAsync(Stream stream, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (payload.Length > MaxFrameBytes)
        {
            throw new IpcProtocolException($"Frame of {payload.Length} bytes exceeds the {MaxFrameBytes} byte limit.");
        }

        var header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)payload.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <returns>Çerçeve; karşı taraf çerçeve sınırında temiz kapattıysa <c>null</c>.</returns>
    public static async Task<byte[]?> ReadAsync(Stream stream, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[4];
        var read = await ReadExactlyOrEofAsync(stream, header, ct).ConfigureAwait(false);
        if (read == 0)
        {
            return null;
        }

        if (read < header.Length)
        {
            throw new IpcProtocolException("Connection closed inside a frame header.");
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length > MaxFrameBytes)
        {
            throw new IpcProtocolException($"Incoming frame of {length} bytes exceeds the {MaxFrameBytes} byte limit.");
        }

        var payload = new byte[length];
        if (await ReadExactlyOrEofAsync(stream, payload, ct).ConfigureAwait(false) < length)
        {
            throw new IpcProtocolException("Connection closed inside a frame.");
        }

        return payload;
    }

    private static async Task<int> ReadExactlyOrEofAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer[total..], ct).ConfigureAwait(false);
            if (n == 0)
            {
                break;
            }

            total += n;
        }

        return total;
    }
}
