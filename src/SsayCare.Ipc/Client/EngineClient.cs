using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Principal;
using SsayCare.Core;
using SsayCare.Core.Actions;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Ipc.Client;

public sealed class EngineCommandException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Engine istemcisi (UI ve CLI). Bağlantıda sunucu sürecinin servis olduğunu doğrulamak için
/// <see cref="ServerVerifier"/> kullanılır (pipe squatting'e karşı, ADR-0004).
/// </summary>
public sealed class EngineClient : IAsyncDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<Guid, PendingCall> _pending = new();
    private readonly CancellationTokenSource _shutdown = new();
    private Task? _readLoop;
    private volatile bool _closed;

    private EngineClient(NamedPipeClientStream pipe) => _pipe = pipe;

    /// <summary>Okuma döngüsü bittiyse false; uzun ömürlü istemciler (UI) bu durumda yeniden bağlanır.</summary>
    public bool IsConnected => !_closed;

    /// <summary>Sunucu süreci doğrulayıcısı (PID → beklenen servis). Testlerde gevşetilebilir.</summary>
    public delegate bool ServerVerifier(NamedPipeClientStream pipe);

    public static async Task<(EngineClient Client, HelloResult Hello)> ConnectAsync(
        string pipeName,
        ServerVerifier verifyServer,
        TimeSpan timeout,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(verifyServer);
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Impersonation);
        try
        {
            await pipe.ConnectAsync(timeout, ct).ConfigureAwait(false);
            if (!verifyServer(pipe))
            {
                throw new EngineCommandException("ipc.untrusted-server", "The pipe server is not the SSAY Care engine.");
            }
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        var client = new EngineClient(pipe);
        client._readLoop = Task.Run(client.ReadLoopAsync, CancellationToken.None);
        var hello = await client.SendAsync<HelloResult>(
            new HelloCommand(AppInfo.IpcProtocolVersion, typeof(EngineClient).Assembly.GetName().Version?.ToString() ?? "0"),
            null,
            ct).ConfigureAwait(false);

        if (hello.ProtocolVersion != AppInfo.IpcProtocolVersion)
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw new EngineCommandException("ipc.version-mismatch", $"Engine protocol {hello.ProtocolVersion}, client {AppInfo.IpcProtocolVersion}.");
        }

        return (client, hello);
    }

    public async Task<TResult> SendAsync<TResult>(IpcCommand command, IProgress<ActionProgress>? progress, CancellationToken ct)
        where TResult : IpcResult
    {
        var id = Guid.NewGuid();
        var call = new PendingCall(progress);
        _pending[id] = call;

        // Okuma döngüsü bitmişse finally bloğu bu çağrıyı görmemiş olabilir; askıda kalmasın.
        if (_closed)
        {
            _pending.TryRemove(id, out _);
            throw Disconnected();
        }

        try
        {
            var bytes = IpcJsonContext.Serialize(new RequestMessage(id, command));
            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await FrameCodec.WriteAsync(_pipe, bytes, ct).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }

            using (ct.Register(() => call.Completion.TrySetCanceled(ct)))
            {
                var response = await call.Completion.Task.ConfigureAwait(false);
                if (response.Error is { } error)
                {
                    throw new EngineCommandException(error.Code, error.Message);
                }

                return response.Result as TResult
                       ?? throw new EngineCommandException("ipc.unexpected-result", $"Expected {typeof(TResult).Name}, got {response.Result?.GetType().Name ?? "null"}.");
            }
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        await _pipe.DisposeAsync().ConfigureAwait(false);
        if (_readLoop is not null)
        {
            try
            {
                await _readLoop.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException or IpcProtocolException)
            {
                // Kapanış sırasında beklenen; protokol ihlali çağrılara zaten ipc.disconnected olarak iletildi.
            }
        }

        _shutdown.Dispose();
        _writeLock.Dispose();
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_shutdown.IsCancellationRequested)
            {
                var frame = await FrameCodec.ReadAsync(_pipe, _shutdown.Token).ConfigureAwait(false);
                if (frame is null)
                {
                    break;
                }

                switch (IpcJsonContext.Deserialize(frame))
                {
                    case ResponseMessage response when _pending.TryGetValue(response.CorrelationId, out var call):
                        call.Completion.TrySetResult(response);
                        break;
                    case EventMessage { Event: ProgressEvent p } evt when _pending.TryGetValue(evt.CorrelationId, out var call):
                        call.Progress?.Report(p.Progress);
                        break;
                }
            }
        }
        finally
        {
            _closed = true;
            foreach (var call in _pending.Values)
            {
                call.Completion.TrySetException(Disconnected());
            }
        }
    }

    private static EngineCommandException Disconnected() => new("ipc.disconnected", "Engine connection closed.");

    private sealed class PendingCall(IProgress<ActionProgress>? progress)
    {
        public IProgress<ActionProgress>? Progress { get; } = progress;

        public TaskCompletionSource<ResponseMessage> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
