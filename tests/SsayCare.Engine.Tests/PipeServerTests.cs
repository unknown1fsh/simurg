using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using SsayCare.Core;
using SsayCare.Core.Primitives;
using SsayCare.Engine.Commands;
using SsayCare.Engine.Ipc;
using SsayCare.Engine.Tests.Fakes;
using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;
using SsayCare.Platform.Security;
using SsayCare.Safety.Journal;
using SsayCare.Testing;

namespace SsayCare.Engine.Tests;

/// <summary>Gerçek named pipe üzerinden uçtan uca: el sıkışma, şema dışı mesaj, büyük çerçeve, squatting.</summary>
public sealed class PipeServerTests : IAsyncLifetime
{
    private readonly string _pipeName = "SsayCare.Tests." + Guid.NewGuid().ToString("N");
    private readonly TempDirectory _temp = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _servers = [];
    private CommandDispatcher _dispatcher = null!;

    public async ValueTask InitializeAsync()
    {
        var clock = new FakeClock();
        var journal = await SqliteChangeJournal.OpenAsync(_temp.Combine("journal.db"), clock, CancellationToken.None);
        _dispatcher = new CommandDispatcher(
            new ActionCatalog([]),
            new AnalysisCache(clock, TimeSpan.FromMinutes(15)),
            journal,
            new FakeRestorePoints(),
            new FakeOs(TestOs.Win11Pro24H2),
            new FakeScopedFactory(journal, new InMemoryRegistry(), clock, _temp.Path),
            new QuickCleanPolicy([]),
            new ReportCatalog([]),
            new SettingsDriftDetector(journal, new FakeScopedFactory(journal, new InMemoryRegistry(), clock, _temp.Path), new DriftPolicy(new HashSet<ActionId>())),
            new HealthService(HealthPolicy.Default, new ReportCatalog([]), new FakeScopedFactory(journal, new InMemoryRegistry(), clock, _temp.Path), new FakeRestorePoints(), new FakeMetricsProbe(), new InMemoryMetricsStore(), clock));
        await StartServerAsync(new PipeServerOptions(_pipeName, PipeSecurityFactory.CreateCurrentUserSecurity));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try
        {
            await Task.WhenAll(_servers);
        }
        catch (OperationCanceledException)
        {
        }

        _stop.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _temp.Dispose();
    }

    [Fact]
    public async Task Client_handshakes_and_queries_over_the_real_pipe()
    {
        var (client, hello) = await EngineClient.ConnectAsync(_pipeName, p => PipeProcessInfo.GetServerProcessId(p) == Environment.ProcessId, TimeSpan.FromSeconds(5), CancellationToken.None);
        await using (client)
        {
            hello.ProtocolVersion.Should().Be(AppInfo.IpcProtocolVersion);
            using var me = WindowsIdentity.GetCurrent();
            hello.UserName.Should().Be(me.Name);

            var list = await client.SendAsync<ChangesetListResult>(new ListChangesetsCommand(10), null, CancellationToken.None);
            list.Changesets.Should().BeEmpty();

            var error = () => client.SendAsync<AnalyzeResult>(new AnalyzeCommand(new ActionId("cleaning.not.registered"), new AnalyzeOptions()), null, CancellationToken.None);
            (await error.Should().ThrowAsync<EngineCommandException>()).Which.Code.Should().Be("action.not-found");
        }
    }

    [Fact]
    public async Task Client_refuses_an_untrusted_server()
    {
        var act = () => EngineClient.ConnectAsync(_pipeName, _ => false, TimeSpan.FromSeconds(5), CancellationToken.None);
        await act.Should().ThrowAsync<EngineCommandException>();
    }

    [Fact]
    public async Task Command_before_hello_is_refused_and_connection_closed()
    {
        await using var pipe = await RawConnectAsync();
        await FrameCodec.WriteAsync(pipe, IpcJsonContext.Serialize(new RequestMessage(Guid.NewGuid(), new ListChangesetsCommand(5))), CancellationToken.None);

        var response = (ResponseMessage)IpcJsonContext.Deserialize((await FrameCodec.ReadAsync(pipe, CancellationToken.None))!);
        response.Error!.Code.Should().Be("ipc.hello-required");
        (await ReadUntilClosedAsync(pipe)).Should().BeTrue();
    }

    [Fact]
    public async Task Oversized_frame_closes_the_connection()
    {
        await using var pipe = await RawConnectAsync();
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)FrameCodec.MaxFrameBytes + 1);
        await pipe.WriteAsync(header, TestContext.Current.CancellationToken);
        await pipe.FlushAsync(TestContext.Current.CancellationToken);

        (await ReadUntilClosedAsync(pipe)).Should().BeTrue();
    }

    [Fact]
    public async Task Out_of_schema_message_closes_the_connection()
    {
        await using var pipe = await RawConnectAsync();
        var json = """{"$type":"request","CorrelationId":"00000000-0000-0000-0000-000000000001","Command":{"$command":"hello","ProtocolVersion":1,"ClientVersion":"x","Path":"C:\\Windows"}}""";
        await FrameCodec.WriteAsync(pipe, Encoding.UTF8.GetBytes(json), CancellationToken.None);

        (await ReadUntilClosedAsync(pipe)).Should().BeTrue();
    }

    [Fact]
    public void A_squatted_pipe_name_cannot_be_claimed_as_first_instance()
    {
        var name = "SsayCare.Tests.Squat." + Guid.NewGuid().ToString("N");
        using var squatter = new NamedPipeServerStream(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

        var act = () => NamedPipeServerStreamAcl.Create(
            name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, PipeSecurityFactory.CreateCurrentUserSecurity());

        act.Should().Throw<Exception>().Which.Should().Match<Exception>(e => e is UnauthorizedAccessException || e is IOException);
    }

    private static async Task<bool> ReadUntilClosedAsync(Stream pipe)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[256];
        try
        {
            while (await pipe.ReadAsync(buffer, timeout.Token) > 0)
            {
            }

            return true;
        }
        catch (IOException)
        {
            return true;
        }
    }

    [Fact]
    public async Task Client_that_never_says_hello_is_disconnected_after_the_handshake_timeout()
    {
        var name = await StartServerAsync(new PipeServerOptions(NewName(), PipeSecurityFactory.CreateCurrentUserSecurity, HandshakeTimeout: TimeSpan.FromMilliseconds(300)));
        await using var idle = await RawConnectAsync(name);

        (await ReadUntilClosedAsync(idle)).Should().BeTrue();
    }

    [Fact]
    public async Task Exhausted_instances_do_not_stop_the_server()
    {
        var name = await StartServerAsync(new PipeServerOptions(NewName(), PipeSecurityFactory.CreateCurrentUserSecurity, MaxConnections: 1, HandshakeTimeout: TimeSpan.FromMilliseconds(500)));

        // Tek yuva boşta bekleyen bir istemciyle doldurulur; el sıkışma zaman aşımı yuvayı geri kazanır.
        await using (var squatter = await RawConnectAsync(name))
        {
            (await ReadUntilClosedAsync(squatter)).Should().BeTrue();
        }

        var (client, hello) = await EngineClient.ConnectAsync(name, static _ => true, TimeSpan.FromSeconds(10), CancellationToken.None);
        await using (client)
        {
            hello.ProtocolVersion.Should().Be(AppInfo.IpcProtocolVersion);
        }
    }

    private static string NewName() => "SsayCare.Tests." + Guid.NewGuid().ToString("N");

    private async Task<string> StartServerAsync(PipeServerOptions options)
    {
        var verifier = new WindowsCallerVerifier(new ClientSignaturePolicy(false, new HashSet<string>()), new AuthenticodeVerifier());
        var server = new PipeServer(options, verifier, _dispatcher, NullLogger<PipeServer>.Instance);
        _servers.Add(Task.Run(() => server.RunAsync(_stop.Token)));

        // \\.\pipe\ dizinini listelemek pipe'a bağlanmaz (File.Exists bağlanıp bir dinleme örneğini tüketir).
        for (var i = 0; i < 200 && !Directory.EnumerateFiles(@"\\.\pipe\").Any(p => p.EndsWith(options.PipeName, StringComparison.OrdinalIgnoreCase)); i++)
        {
            await Task.Delay(25);
        }

        return options.PipeName;
    }

    private Task<NamedPipeClientStream> RawConnectAsync() => RawConnectAsync(_pipeName);

    private static async Task<NamedPipeClientStream> RawConnectAsync(string name)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Impersonation);
        await pipe.ConnectAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        return pipe;
    }
}
