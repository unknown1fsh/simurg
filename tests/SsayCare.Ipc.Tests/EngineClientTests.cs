using System.IO.Pipes;
using System.Text;
using SsayCare.Core;
using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Ipc.Tests;

/// <summary>Uzun ömürlü UI bağlantısı için istemci dayanıklılığı: bozuk sunucu yanıtı süreci düşürmez, kopuk bağlantı askıda bırakmaz.</summary>
public sealed class EngineClientTests
{
    [Fact]
    public async Task Malformed_server_frame_fails_pending_and_later_calls_without_crashing_dispose()
    {
        var name = "SsayCare.Tests.Client." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync(TestContext.Current.CancellationToken);
            var hello = (RequestMessage)IpcJsonContext.Deserialize((await FrameCodec.ReadAsync(server, TestContext.Current.CancellationToken))!);
            await FrameCodec.WriteAsync(server, IpcJsonContext.Serialize(new ResponseMessage(hello.CorrelationId, new HelloResult(AppInfo.IpcProtocolVersion, "1", "u", false), null)), TestContext.Current.CancellationToken);

            await FrameCodec.ReadAsync(server, TestContext.Current.CancellationToken);
            await FrameCodec.WriteAsync(server, Encoding.UTF8.GetBytes("""{"$type":"response","Garbage":true}"""), TestContext.Current.CancellationToken);
        }, TestContext.Current.CancellationToken);

        var (client, _) = await EngineClient.ConnectAsync(name, static _ => true, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var pending = () => client.SendAsync<EngineStatusResult>(new GetEngineStatusCommand(), null, TestContext.Current.CancellationToken);
        (await pending.Should().ThrowAsync<EngineCommandException>()).Which.Code.Should().Be("ipc.disconnected");
        await serverTask;

        client.IsConnected.Should().BeFalse();
        var later = () => client.SendAsync<EngineStatusResult>(new GetEngineStatusCommand(), null, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        (await later.Should().ThrowAsync<EngineCommandException>()).Which.Code.Should().Be("ipc.disconnected");

        var dispose = async () => await client.DisposeAsync();
        await dispose.Should().NotThrowAsync();
    }
}
