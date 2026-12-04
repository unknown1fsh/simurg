using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SsayCare.Core.Changes;
using SsayCare.Core.Safety;
using SsayCare.Engine.Ipc;

namespace SsayCare.Engine.Hosting;

/// <summary>
/// Açılış kurtarması → karantina TTL temizliği → pipe sunucusu. Yarım kalan changeset'ler otomatik geri alınmaz;
/// <see cref="ChangesetOutcome.Interrupted"/> olarak işaretlenip kullanıcıya önerilir.
/// </summary>
internal sealed partial class EngineHostedService(
    IChangeJournal journal,
    IQuarantine quarantine,
    PipeServer server,
    ILogger<EngineHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverInterruptedAsync(stoppingToken).ConfigureAwait(false);
        var purge = RunPurgeLoopAsync(stoppingToken);
        await server.RunAsync(stoppingToken).ConfigureAwait(false);
        await purge.ConfigureAwait(false);
    }

    private async Task RecoverInterruptedAsync(CancellationToken ct)
    {
        // Engine henüz hiçbir istek kabul etmediğinden, tamamlanmamış her changeset önceki bir oturumdan kalmıştır.
        foreach (var changeset in await journal.FindInterruptedAsync(ct).ConfigureAwait(false))
        {
            if (changeset.Outcome is null)
            {
                await journal.CompleteChangesetAsync(changeset.Id, ChangesetOutcome.Interrupted, ct).ConfigureAwait(false);
                LogInterrupted(logger, changeset.Id, changeset.Action, changeset.EntryCount);
            }
        }
    }

    private async Task RunPurgeLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(PurgeInterval);
        do
        {
            try
            {
                foreach (var item in await quarantine.PurgeExpiredAsync(ct).ConfigureAwait(false))
                {
                    LogPurged(logger, item.OriginalPath, item.Changeset);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogPurgeFailed(logger, ex);
            }
        }
        while (await WaitAsync(timer, ct).ConfigureAwait(false));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Interrupted changeset {ChangesetId} ({Action}, {EntryCount} entries) found at startup; offering rollback")]
    private static partial void LogInterrupted(ILogger logger, SsayCare.Core.Primitives.ChangesetId changesetId, SsayCare.Core.Primitives.ActionId action, int entryCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Quarantine item expired and purged: {OriginalPath} (changeset {ChangesetId})")]
    private static partial void LogPurged(ILogger logger, string originalPath, SsayCare.Core.Primitives.ChangesetId changesetId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Quarantine purge failed")]
    private static partial void LogPurgeFailed(ILogger logger, Exception exception);
}
