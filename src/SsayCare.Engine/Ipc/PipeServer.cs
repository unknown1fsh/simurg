using System.IO.Pipes;
using Microsoft.Extensions.Logging;
using SsayCare.Core.Actions;
using SsayCare.Core.Exceptions;
using SsayCare.Engine.Commands;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Engine.Ipc;

/// <param name="HandshakeTimeout">Bağlanan istemci <c>hello</c>'yu bu süre içinde göndermezse bağlantı kapatılır (yuva tüketme saldırısı).</param>
internal sealed record PipeServerOptions(string PipeName, Func<PipeSecurity> Security, int MaxConnections = 8, TimeSpan? HandshakeTimeout = null)
{
    public TimeSpan EffectiveHandshakeTimeout => HandshakeTimeout ?? TimeSpan.FromSeconds(10);
}

/// <summary>
/// ACL'li pipe sunucusu. İlk örnek <c>FirstPipeInstance</c> ile açılır: aynı adla önceden açılmış bir pipe
/// (squatting) varsa Engine başlamaz. Her bağlantıda ilk mesaj <see cref="HelloCommand"/> olmalıdır.
/// </summary>
internal sealed partial class PipeServer(PipeServerOptions options, ICallerVerifier verifier, CommandDispatcher dispatcher, ILogger<PipeServer> logger)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var connections = new List<Task>();
        var first = true;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = NamedPipeServerStreamAcl.Create(
                    options.PipeName,
                    PipeDirection.InOut,
                    options.MaxConnections,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None),
                    inBufferSize: 64 * 1024,
                    outBufferSize: 64 * 1024,
                    options.Security());
            }
            catch (IOException) when (!first && connections.Exists(static t => !t.IsCompleted))
            {
                // Tüm örnekler meşgul: döngüyü düşürmek yerine bir bağlantının bitmesini bekle.
                LogInstancesBusy(logger, options.MaxConnections);
                try
                {
                    await Task.WhenAny(connections.Where(static t => !t.IsCompleted)).WaitAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                connections.RemoveAll(static t => t.IsCompleted);
                continue;
            }

            first = false;

            try
            {
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                break;
            }

            connections.RemoveAll(static t => t.IsCompleted);
            connections.Add(Task.Run(() => HandleConnectionAsync(pipe, ct), CancellationToken.None));
        }

        await Task.WhenAll(connections).ConfigureAwait(false);
    }

    private async Task HandleConnectionAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe.ConfigureAwait(false))
        {
            CallerVerification verification;
            try
            {
                verification = verifier.Verify(pipe);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                LogVerificationError(logger, ex);
                return;
            }

            if (verification.Caller is not { } caller)
            {
                LogRejected(logger, verification.RejectionReason ?? "unknown");
                return;
            }

            using (caller)
            {
                LogConnected(logger, caller.Identity.UserName, caller.ProcessId, caller.ImagePath ?? "?");
                using var writeLock = new SemaphoreSlim(1, 1);
                try
                {
                    await ServeAsync(pipe, caller, writeLock, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IpcProtocolException or IOException or OperationCanceledException or ObjectDisposedException)
                {
                    LogDisconnected(logger, caller.ProcessId, ex.Message);
                }
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CallerContext caller, SemaphoreSlim writeLock, CancellationToken ct)
    {
        var greeted = false;
        while (!ct.IsCancellationRequested)
        {
            byte[]? frame;
            if (greeted)
            {
                frame = await FrameCodec.ReadAsync(pipe, ct).ConfigureAwait(false);
            }
            else
            {
                using var handshake = CancellationTokenSource.CreateLinkedTokenSource(ct);
                handshake.CancelAfter(options.EffectiveHandshakeTimeout);
                frame = await FrameCodec.ReadAsync(pipe, handshake.Token).ConfigureAwait(false);
            }
            if (frame is null)
            {
                return;
            }

            if (IpcJsonContext.Deserialize(frame) is not RequestMessage request)
            {
                throw new IpcProtocolException("Only requests are accepted.");
            }

            if (!greeted && request.Command is not HelloCommand)
            {
                await SendAsync(pipe, writeLock, new ResponseMessage(request.CorrelationId, null, new IpcError("ipc.hello-required", "Send hello first.")), ct).ConfigureAwait(false);
                return;
            }

            greeted = true;
            var progress = new Progress<ActionProgress>(p =>
                _ = SendAsync(pipe, writeLock, new EventMessage(request.CorrelationId, new ProgressEvent(p)), CancellationToken.None));

            ResponseMessage response;
            try
            {
                var result = await dispatcher.DispatchAsync(caller, request.Command, progress, ct).ConfigureAwait(false);
                response = new ResponseMessage(request.CorrelationId, result, null);
            }
            catch (SsayCareException ex)
            {
                LogCommandRejected(logger, request.Command.GetType().Name, ex.ErrorCode, ex.Message);
                response = new ResponseMessage(request.CorrelationId, null, new IpcError(ex.ErrorCode, ex.Message));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Ayrıntılar yalnızca Engine log'unda; pipe'tan stack trace çıkmaz.
                LogCommandFailed(logger, request.Command.GetType().Name, request.CorrelationId, ex);
                response = new ResponseMessage(request.CorrelationId, null, new IpcError("engine.internal", $"Internal error (correlation {request.CorrelationId})."));
            }

            await SendAsync(pipe, writeLock, response, ct).ConfigureAwait(false);
        }
    }

    private static async Task SendAsync(Stream pipe, SemaphoreSlim writeLock, IpcMessage message, CancellationToken ct)
    {
        var bytes = IpcJsonContext.Serialize(message);
        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteAsync(pipe, bytes, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // İstemci gitti; bağlantı döngüsü kendi kapanır.
        }
        finally
        {
            writeLock.Release();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "All {MaxConnections} pipe instances are busy; waiting for a connection to close")]
    private static partial void LogInstancesBusy(ILogger logger, int maxConnections);

    [LoggerMessage(Level = LogLevel.Information, Message = "Client connected: {User} pid={ProcessId} image={Image}")]
    private static partial void LogConnected(ILogger logger, string user, int processId, string image);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Client rejected: {Reason}")]
    private static partial void LogRejected(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Client verification failed")]
    private static partial void LogVerificationError(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Client pid={ProcessId} disconnected: {Reason}")]
    private static partial void LogDisconnected(ILogger logger, int processId, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Command {Command} rejected: {Code} {Message}")]
    private static partial void LogCommandRejected(ILogger logger, string command, string code, string message);

    [LoggerMessage(Level = LogLevel.Error, Message = "Command {Command} failed (correlation {CorrelationId})")]
    private static partial void LogCommandFailed(ILogger logger, string command, Guid correlationId, Exception exception);
}
