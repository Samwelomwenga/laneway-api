using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public sealed partial class ExportRecordSweeper : BackgroundService
{
    [LoggerMessage(EventId = 1, EventName = "SweepFailed", Level = LogLevel.Warning,
        Message = "An export record sweep failed. The next sweep retries it.")]
    private static partial void SweepFailed(ILogger logger, Exception exception);

    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(365);

    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly ILogger<ExportRecordSweeper> _logger;

    public ExportRecordSweeper(IServiceScopeFactory scopes, TimeProvider time, ILogger<ExportRecordSweeper> logger)
    {
        _scopes = scopes;
        _time = time;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var ticks = new PeriodicTimer(Interval);
        while (await ticks.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                SweepFailed(_logger, exception);
            }
        }
    }

    public async Task<int> SweepAsync(CancellationToken token)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var cutoff = _time.GetUtcNow().UtcDateTime - KeptFor;
        var old = context.ExportRecords.Where(record => record.StartedAt <= cutoff);
        if (!await old.AnyAsync(token))
        {
            return 0;
        }

        using var span = WorkerSpans.Worker.StartRoot(nameof(ExportRecordSweeper));
        return await old.ExecuteDeleteAsync(token);
    }
}
