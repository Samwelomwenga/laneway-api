using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public sealed partial class ErasureWorker : BackgroundService
{
    [LoggerMessage(EventId = 1, EventName = "PollFailed", Level = LogLevel.Warning,
        Message = "An erasure poll failed. The next poll retries it.")]
    private static partial void PollFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 2, EventName = "BrevoLogsDeleted", Level = LogLevel.Information,
        Message = "Deleted a purged address's Brevo logs on attempt {Attempts}.")]
    private static partial void BrevoLogsDeleted(ILogger logger, int attempts);

    [LoggerMessage(EventId = 3, EventName = "BrevoLogDeleteRetrying", Level = LogLevel.Information,
        Message = "A Brevo log delete failed with status {Status}. It retries at {NextAttemptAt}.")]
    private static partial void BrevoLogDeleteRetrying(ILogger logger, int? status, DateTime nextAttemptAt);

    [LoggerMessage(EventId = 4, EventName = "BrevoLogDeleteAbandoned", Level = LogLevel.Warning,
        Message = "A Brevo log delete gave up after {Attempts} attempts. Brevo's 1-month retention removes the logs.")]
    private static partial void BrevoLogDeleteAbandoned(ILogger logger, int attempts);

    [LoggerMessage(EventId = 5, EventName = "LedgerWritten", Level = LogLevel.Information,
        Message = "Wrote an erasure ledger event on attempt {Attempts}.")]
    private static partial void LedgerWritten(ILogger logger, int attempts);

    [LoggerMessage(EventId = 6, EventName = "LedgerWriteRetrying", Level = LogLevel.Warning,
        Message = "An erasure ledger write failed. It retries at {NextAttemptAt}.")]
    private static partial void LedgerWriteRetrying(ILogger logger, DateTime nextAttemptAt, Exception exception);

    [LoggerMessage(EventId = 7, EventName = "LedgerExpired", Level = LogLevel.Information,
        Message = "Removed {Removed} erasure ledger events older than 90 days.")]
    private static partial void LedgerExpired(ILogger logger, int removed);

    private const int Candidates = 20;

    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan ExpiryInterval = TimeSpan.FromHours(1);

    private static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6)];

    private readonly IServiceScopeFactory _scopes;
    private readonly ErasureSignal _signal;
    private readonly TimeProvider _time;
    private readonly IErasureLedger _ledger;
    private readonly ILogger<ErasureWorker> _logger;
    private DateTime _nextExpiryAt = DateTime.MinValue;

    public ErasureWorker(
        IServiceScopeFactory scopes,
        ErasureSignal signal,
        IErasureLedger ledger,
        TimeProvider time,
        ILogger<ErasureWorker> logger)
    {
        _scopes = scopes;
        _signal = signal;
        _ledger = ledger;
        _time = time;
        _logger = logger;
    }

    public static TimeSpan RetryDelay(int attempts) => RetryDelays[Math.Min(attempts, RetryDelays.Length) - 1];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _signal.WaitAsync(PollInterval, stoppingToken);
                while (await ClaimAsync<LedgerWrite>(stoppingToken) is { } write)
                {
                    await WriteLedgerAsync(write, stoppingToken);
                }

                while (await ClaimAsync<BrevoLogDelete>(stoppingToken) is { } claimed)
                {
                    await DeleteLogsAsync(claimed, stoppingToken);
                }

                await ExpireLedgerAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                PollFailed(_logger, exception);
            }
        }
    }

    private async Task<T?> ClaimAsync<T>(CancellationToken token) where T : class, IOutboxRow
    {
        await using var scope = _scopes.CreateAsyncScope();
        var rows = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Set<T>();
        var now = _time.GetUtcNow().UtcDateTime;
        var due = await rows
            .AsNoTracking()
            .Where(d => d.NextAttemptAt <= now)
            .OrderBy(d => d.NextAttemptAt)
            .Select(d => d.Id)
            .Take(Candidates)
            .ToListAsync(token);
        foreach (var id in due)
        {
            var claimed = await rows
                .Where(d => d.Id == id && d.NextAttemptAt <= now)
                .ExecuteUpdateAsync(
                    d => d.SetProperty(e => e.NextAttemptAt, now + Lease).SetProperty(e => e.Attempts, e => e.Attempts + 1),
                    token);
            if (claimed == 1)
            {
                return await rows.AsNoTracking().SingleAsync(d => d.Id == id, token);
            }
        }

        return null;
    }

    private async Task WriteLedgerAsync(LedgerWrite claimed, CancellationToken token)
    {
        using var span = WorkerSpans.Worker.StartRoot(nameof(LedgerWrite));
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        try
        {
            await _ledger.WriteAsync(
                claimed.Id, new LedgerEvent(claimed.UserId, claimed.Kind, claimed.DeletionDate, claimed.CreatedAt), token);
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            var nextAttemptAt = _time.GetUtcNow().UtcDateTime + RetryDelay(claimed.Attempts);
            await database.LedgerWrites
                .Where(w => w.Id == claimed.Id && w.Attempts == claimed.Attempts)
                .ExecuteUpdateAsync(w => w.SetProperty(e => e.NextAttemptAt, nextAttemptAt), token);
            LedgerWriteRetrying(_logger, nextAttemptAt, exception);
            return;
        }

        await database.LedgerWrites.Where(w => w.Id == claimed.Id).ExecuteDeleteAsync(token);
        LedgerWritten(_logger, claimed.Attempts);
    }

    private async Task ExpireLedgerAsync(CancellationToken token)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        if (now < _nextExpiryAt)
        {
            return;
        }

        _nextExpiryAt = now + ExpiryInterval;
        var removed = await _ledger.RemoveWrittenBeforeAsync(now - LedgerWrite.KeepFor, token);
        if (removed > 0)
        {
            LedgerExpired(_logger, removed);
        }
    }

    private async Task DeleteLogsAsync(BrevoLogDelete claimed, CancellationToken token)
    {
        using var span = WorkerSpans.Worker.StartRoot(nameof(BrevoLogDelete));
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var now = _time.GetUtcNow().UtcDateTime;
        if (now - claimed.CreatedAt > BrevoLogDelete.GiveUpAfter)
        {
            await database.BrevoLogDeletes.Where(d => d.Id == claimed.Id).ExecuteDeleteAsync(token);
            BrevoLogDeleteAbandoned(_logger, claimed.Attempts - 1);
            return;
        }

        int? status;
        try
        {
            await scope.ServiceProvider.GetRequiredService<IEmailProvider>().DeleteLogsAsync(claimed.Address, token);
            await database.BrevoLogDeletes.Where(d => d.Id == claimed.Id).ExecuteDeleteAsync(token);
            BrevoLogsDeleted(_logger, claimed.Attempts);
            return;
        }
        catch (EmailProviderException answered)
        {
            status = answered.Status;
        }
        catch (HttpRequestException)
        {
            status = null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            status = null;
        }

        var nextAttemptAt = now + RetryDelay(claimed.Attempts);
        await database.BrevoLogDeletes
            .Where(d => d.Id == claimed.Id && d.Attempts == claimed.Attempts)
            .ExecuteUpdateAsync(d => d.SetProperty(e => e.NextAttemptAt, nextAttemptAt), token);
        BrevoLogDeleteRetrying(_logger, status, nextAttemptAt);
    }
}
