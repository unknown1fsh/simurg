using System.Buffers.Binary;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Ipc.Tests;

public sealed class FrameCodecTests
{
    [Fact]
    public async Task Frames_round_trip()
    {
        using var stream = new MemoryStream();
        await FrameCodec.WriteAsync(stream, "abc"u8.ToArray(), CancellationToken.None);
        await FrameCodec.WriteAsync(stream, Array.Empty<byte>(), CancellationToken.None);
        stream.Position = 0;

        (await FrameCodec.ReadAsync(stream, CancellationToken.None)).Should().Equal("abc"u8.ToArray());
        (await FrameCodec.ReadAsync(stream, CancellationToken.None)).Should().BeEmpty();
        (await FrameCodec.ReadAsync(stream, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Oversized_outgoing_frame_is_refused()
    {
        using var stream = new MemoryStream();
        var act = () => FrameCodec.WriteAsync(stream, new byte[FrameCodec.MaxFrameBytes + 1], CancellationToken.None);
        await act.Should().ThrowAsync<IpcProtocolException>();
    }

    [Fact]
    public async Task Oversized_incoming_header_is_refused_without_allocating()
    {
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, uint.MaxValue);
        using var stream = new MemoryStream(header);

        var act = () => FrameCodec.ReadAsync(stream, CancellationToken.None);
        await act.Should().ThrowAsync<IpcProtocolException>();
    }

    [Theory]
    [InlineData(new byte[] { 1, 0 })]
    [InlineData(new byte[] { 5, 0, 0, 0, 1, 2 })]
    public async Task Truncated_frames_are_protocol_errors(byte[] data)
    {
        using var stream = new MemoryStream(data);
        var act = () => FrameCodec.ReadAsync(stream, CancellationToken.None);
        await act.Should().ThrowAsync<IpcProtocolException>();
    }
}
