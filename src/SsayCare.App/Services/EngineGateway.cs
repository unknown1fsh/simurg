using System.IO;
using SsayCare.Core;
using SsayCare.Core.Actions;
using SsayCare.Ipc.Client;
using SsayCare.Ipc.Protocol;

namespace SsayCare.App.Services;

public enum EngineConnectionState
{
    Unknown,
    Connected,
    Unavailable,
}

/// <summary>UI'ın Engine'e tek kapısı. ViewModel'ler yalnızca bunu görür (test edilebilirlik, katman sınırı).</summary>
public interface IEngineGateway
{
    EngineConnectionState State { get; }

    HelloResult? Session { get; }

    event EventHandler? StateChanged;

    Task<TResult> SendAsync<TResult>(IpcCommand command, IProgress<ActionProgress>? progress, CancellationToken ct)
        where TResult : IpcResult;
}

/// <summary>
/// Kalıcı pipe bağlantısı; kopunca bir sonraki komutta yeniden bağlanır. Komutlar <b>otomatik tekrarlanmaz</b>:
/// Apply idempotent değildir, kopan bir Apply'ın sonucu Geçmiş sayfasından (journal) okunur.
/// </summary>
public sealed class EngineGateway : IEngineGateway, IAsyncDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly EngineClient.ServerVerifier _verifier;
    private EngineClient? _client;

    public EngineGateway()
    {
#if DEBUG
        // Geliştirmede konsol modundaki Engine kabul edilir; Release yalnızca kurulu servisi kabul eder (EngineServerTrust).
        _verifier = EngineServerTrust.Create(allowDevelopmentEngine: true);
#else
        _verifier = EngineServerTrust.Create(allowDevelopmentEngine: false);
#endif
    }

    public EngineConnectionState State { get; private set; }

    public HelloResult? Session { get; private set; }

    public event EventHandler? StateChanged;

    public async Task<TResult> SendAsync<TResult>(IpcCommand command, IProgress<ActionProgress>? progress, CancellationToken ct)
        where TResult : IpcResult
    {
        var client = await ConnectAsync(ct);
        try
        {
            return await client.SendAsync<TResult>(command, progress, ct);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            SetState(EngineConnectionState.Unavailable, null);
            throw new EngineCommandException("ipc.disconnected", ex.Message);
        }
        catch (EngineCommandException ex) when (ex.Code == "ipc.disconnected")
        {
            SetState(EngineConnectionState.Unavailable, null);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
        }

        _connectLock.Dispose();
    }

    private async Task<EngineClient> ConnectAsync(CancellationToken ct)
    {
        await _connectLock.WaitAsync(ct);
        try
        {
            if (_client is { IsConnected: true } live)
            {
                return live;
            }

            if (_client is not null)
            {
                await _client.DisposeAsync();
                _client = null;
            }

            try
            {
                var (client, hello) = await EngineClient.ConnectAsync(AppInfo.EnginePipeName, _verifier, ConnectTimeout, ct);
                _client = client;
                SetState(EngineConnectionState.Connected, hello);
                return client;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                SetState(EngineConnectionState.Unavailable, null);
                throw new EngineCommandException("engine.unavailable", ex.Message);
            }
            catch (EngineCommandException)
            {
                SetState(EngineConnectionState.Unavailable, null);
                throw;
            }
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private void SetState(EngineConnectionState state, HelloResult? session)
    {
        var changed = State != state;
        State = state;
        Session = session;
        if (changed)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
