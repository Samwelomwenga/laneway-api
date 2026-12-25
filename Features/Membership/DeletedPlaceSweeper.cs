using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public sealed partial class DeletedPlaceSweeper : BackgroundService
{
    [LoggerMessage(EventId = 1, EventName = "SweepFailed", Level = LogLevel.Warning,
        Message = "A deleted place sweep failed. The next sweep retries it.")]
    private static partial void SweepFailed(ILogger logger, Exception exception);

    public const int BatchSize = 1000;

    public static readonly TimeSpan KeptAfterDeletion = TimeSpan.FromDays(90);

    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly ILogger<DeletedPlaceSweeper> _logger;

    public DeletedPlaceSweeper(IServiceScopeFactory scopes, TimeProvider time, ILogger<DeletedPlaceSweeper> logger)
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

        var cutoff = _time.GetUtcNow().UtcDateTime - KeptAfterDeletion;
        var places = await context.DeletedPlaces
            .Where(place => place.DeletedAt <= cutoff)
            .AsNoTracking()
            .ToListAsync(token);
        if (places.Count == 0)
        {
            return 0;
        }

        using var span = WorkerSpans.Worker.StartRoot(nameof(DeletedPlaceSweeper));
        foreach (var place in places)
        {
            // A board moved out of a workspace keeps its old WorkspaceId on its entries, so a workspace takes only its own.
            var entries = place.PlaceType == ReaderPlace.Board
                ? BoardEntries(context, place.PlaceId)
                : context.ActivityEntries.Where(entry => entry.WorkspaceId == place.PlaceId && entry.BoardId == null);
            int deleted;
            do
            {
                deleted = await entries.OrderBy(entry => entry.Id).Take(BatchSize).ExecuteDeleteAsync(token);
            }
            while (deleted == BatchSize);

            await context.FormerReaders.Where(reader => reader.PlaceId == place.PlaceId).ExecuteDeleteAsync(token);
            await context.DeletedPlaces.Where(row => row.PlaceId == place.PlaceId).ExecuteDeleteAsync(token);
        }

        return places.Count;
    }

    // A card moved between boards shows in both boards' activity, so its entry stays while either board is live.
    private static IQueryable<ActivityEntry> BoardEntries(ApplicationDbContext context, Guid boardId) =>
        context.ActivityEntries.Where(entry =>
            (entry.BoardId == boardId && !context.Boards.Any(board => board.Id == entry.FromBoardId))
            || (entry.FromBoardId == boardId && !context.Boards.Any(board => board.Id == entry.BoardId)));
}
