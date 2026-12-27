using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public sealed partial class AccountPurger : BackgroundService
{
    [LoggerMessage(EventId = 1, EventName = "SweepFailed", Level = LogLevel.Warning,
        Message = "A purge run failed before it reached any user. The next run retries it.")]
    private static partial void SweepFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 2, EventName = "PurgeFailed", Level = LogLevel.Warning,
        Message = "Purging user {UserId} failed and rolled back. The next run retries it.")]
    private static partial void PurgeFailed(ILogger logger, Guid userId, Exception exception);

    [LoggerMessage(EventId = 3, EventName = "PurgeOverdue", Level = LogLevel.Warning,
        Message = "{Overdue} users are more than a day past their deletion date and still not purged.")]
    private static partial void PurgeOverdue(ILogger logger, int overdue);

    [LoggerMessage(EventId = 4, EventName = "UserPurged", Level = LogLevel.Information,
        Message = "Purged user {UserId}.")]
    private static partial void UserPurged(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 5, EventName = "LedgerReplayed", Level = LogLevel.Information,
        Message = "Replayed the erasure ledger: read {Events} events and changed {Applied} users.")]
    private static partial void LedgerReplayed(ILogger logger, int events, int applied);

    [LoggerMessage(EventId = 6, EventName = "LedgerReplayFailed", Level = LogLevel.Warning,
        Message = "Replaying the erasure ledger failed, so this run purges nobody. The next run retries it.")]
    private static partial void LedgerReplayFailed(ILogger logger, Exception exception);

    public static readonly TimeSpan OverdueAfter = TimeSpan.FromDays(1);

    private const int ActivityBatchSize = 500;

    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory _scopes;
    private readonly ErasureSignal _erasures;
    private readonly IErasureLedger _ledger;
    private readonly TimeProvider _time;
    private readonly ILogger<AccountPurger> _logger;
    private bool _replayed;

    public AccountPurger(
        IServiceScopeFactory scopes,
        ErasureSignal erasures,
        IErasureLedger ledger,
        TimeProvider time,
        ILogger<AccountPurger> logger)
    {
        _scopes = scopes;
        _erasures = erasures;
        _ledger = ledger;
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
                await PurgeAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                SweepFailed(_logger, exception);
            }
        }
    }

    public async Task<int> PurgeAsync(CancellationToken token)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        _replayed = _replayed || await TryReplayLedgerAsync(now, token);
        var purged = _replayed ? await PurgeDueAsync(now, token) : 0;

        await using (var scope = _scopes.CreateAsyncScope())
        {
            var overdue = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users
                .CountAsync(User.DueForPurgeAt(now - OverdueAfter), token);
            if (overdue > 0)
            {
                PurgeOverdue(_logger, overdue);
            }
        }

        return purged;
    }

    private async Task<int> PurgeDueAsync(DateTime now, CancellationToken token)
    {
        List<Guid> due;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Users
                .Where(User.DueForPurgeAt(now))
                .OrderBy(user => user.DeletionDate)
                .Select(user => user.Id)
                .ToListAsync(token);
        }

        if (due.Count == 0)
        {
            return 0;
        }

        using var span = WorkerSpans.Worker.StartRoot(nameof(AccountPurger));
        var purged = 0;
        foreach (var userId in due)
        {
            try
            {
                if (await PurgeUserAsync(userId, now, token))
                {
                    purged++;
                    UserPurged(_logger, userId);
                    _erasures.Poke();
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                PurgeFailed(_logger, userId, exception);
            }
        }

        return purged;
    }

    private async Task<bool> TryReplayLedgerAsync(DateTime now, CancellationToken token)
    {
        try
        {
            await ReplayLedgerAsync(now, token);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LedgerReplayFailed(_logger, exception);
            return false;
        }
    }

    // The replay runs before any purge. Otherwise a user whose cancel the restore lost gets purged. See ADR 0018.
    private async Task ReplayLedgerAsync(DateTime now, CancellationToken token)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        List<LedgerEvent> events;
        List<(Guid Id, DateTime? DeletionDate)> stored;

        // One snapshot holds both the stored dates and the events the worker hasn't written yet. The worker deletes a
        // row only after its ledger write. So a row gone before the snapshot is in the ledger, and the ledger read
        // comes after the snapshot starts.
        await using (var snapshot = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token))
        {
            events = await context.LedgerWrites
                .Select(w => new LedgerEvent(w.UserId, w.Kind, w.DeletionDate, w.CreatedAt))
                .ToListAsync(token);
            events.AddRange(await _ledger.ReadAsync(token));
            var ids = events.Select(e => e.UserId).Distinct().ToList();
            stored = (await context.Users
                    .Where(user => ids.Contains(user.Id) && user.PurgedAt == null)
                    .Select(user => new { user.Id, user.DeletionDate })
                    .ToListAsync(token))
                .ConvertAll(user => (user.Id, user.DeletionDate));
            await snapshot.CommitAsync(token);
        }

        var byUser = events.ToLookup(e => e.UserId);
        var applied = 0;
        foreach (var (userId, deletionDate) in stored)
        {
            var step = LedgerReplay.StepFor(deletionDate, byUser[userId]);
            if (step.Action == ReplayAction.Keep)
            {
                continue;
            }

            applied += await context.Users
                .Where(u => u.Id == userId && u.DeletionDate == deletionDate && u.PurgedAt == null)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(u => u.DeletionDate, step.DeletionDate)
                    .SetProperty(u => u.UpdatedAt, now)
                    .SetProperty(u => u.UpdatedBy, userId), token);
        }

        LedgerReplayed(_logger, events.Count, applied);
    }

    private async Task<bool> PurgeUserAsync(Guid userId, DateTime now, CancellationToken token)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(token);
        var address = await context.Users.Where(user => user.Id == userId).Select(user => user.Email).SingleAsync(token);

        // Cancel-deletion updates the same row, so this claim waits on a cancel in flight and then finds no date.
        var claimed = await context.Users
            .Where(user => user.Id == userId)
            .Where(User.DueForPurgeAt(now))
            .ExecuteUpdateAsync(set => set
                .SetProperty(user => user.FirstName, User.DeletedFirstName)
                .SetProperty(user => user.LastName, User.DeletedLastName)
                .SetProperty(user => user.Username, User.DeletedUsername)
                .SetProperty(user => user.Email, string.Empty)
                .SetProperty(user => user.PasswordHash, (string?)null)
                .SetProperty(user => user.PasswordAddedAt, (DateTime?)null)
                .SetProperty(user => user.PhoneNumber, (string?)null)
                .SetProperty(user => user.ProfilePictureUrl, (Uri?)null)
                .SetProperty(user => user.Bio, (string?)null)
                .SetProperty(user => user.Location, (string?)null)
                .SetProperty(user => user.AgeConfirmedAt, (DateTime?)null)
                .SetProperty(user => user.DeletedAt, now)
                .SetProperty(user => user.PurgedAt, now)
                .SetProperty(user => user.UpdatedAt, now)
                .SetProperty(user => user.UpdatedBy, userId), token);
        if (claimed == 0)
        {
            return false;
        }

        await context.Accounts.IgnoreQueryFilters().Where(a => a.UserId == userId).ExecuteDeleteAsync(token);
        await context.ExternalLogins.Where(l => l.UserId == userId).ExecuteDeleteAsync(token);
        await context.TermsAcceptances.Where(a => a.UserId == userId).ExecuteDeleteAsync(token);
        await context.ExportRecords.Where(r => r.UserId == userId).ExecuteDeleteAsync(token);

        await DeleteSoleMemberWorkspacesAsync(context, userId, now, token);
        await context.WorkspaceMembers.Where(m => m.UserId == userId).ExecuteDeleteAsync(token);
        await context.BoardMembers.Where(m => m.UserId == userId).ExecuteDeleteAsync(token);
        await RenameInActivityAsync(context, userId, token);

        context.BrevoLogDeletes.Add(new BrevoLogDelete { Address = address, CreatedAt = now, NextAttemptAt = now });
        await context.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return true;
    }

    private static async Task DeleteSoleMemberWorkspacesAsync(
        ApplicationDbContext context, Guid userId, DateTime now, CancellationToken token)
    {
        var workspaceIds = await context.WorkspaceMembers
            .Where(member => member.UserId == userId)
            .Select(member => member.WorkspaceId)
            .Where(id => !context.WorkspaceMembers.Any(other => other.WorkspaceId == id && other.UserId != userId))
            .ToListAsync(token);
        if (workspaceIds.Count == 0)
        {
            return;
        }

        var boards = await context.Boards.Where(board => workspaceIds.Contains(board.WorkspaceId)).ToListAsync(token);
        foreach (var board in boards)
        {
            await context.RecordBoardDeletionAsync(board, now);
        }

        foreach (var workspaceId in workspaceIds)
        {
            await context.RecordWorkspaceDeletionAsync(workspaceId, now);
        }

        context.Boards.RemoveRange(boards);
        await context.SaveChangesAsync(token);
        await context.WorkSpaces.Where(workspace => workspaceIds.Contains(workspace.Id)).ExecuteDeleteAsync(token);
        context.ChangeTracker.Clear();
    }

    private static async Task RenameInActivityAsync(ApplicationDbContext context, Guid userId, CancellationToken token)
    {
        var after = Guid.Empty;
        while (true)
        {
            var entries = await context.ActivityEntries
                .Where(entry => entry.UserIds.Contains(userId) && entry.Id.CompareTo(after) > 0)
                .OrderBy(entry => entry.Id)
                .Take(ActivityBatchSize)
                .ToListAsync(token);
            foreach (var entry in entries)
            {
                entry.Data = JsonSerializer.SerializeToDocument(Renamed(entry.Data.RootElement, $"{userId}"));
            }

            await context.SaveChangesAsync(token);
            context.ChangeTracker.Clear();
            if (entries.Count < ActivityBatchSize)
            {
                return;
            }

            after = entries[^1].Id;
        }
    }

    private static JsonNode? Renamed(JsonElement element, string userId) => element.ValueKind switch
    {
        JsonValueKind.Object => RenamedObject(element, userId),
        JsonValueKind.Array => new JsonArray([.. element.EnumerateArray().Select(item => Renamed(item, userId))]),
        _ => JsonValue.Create(element)
    };

    private static JsonObject RenamedObject(JsonElement element, string userId)
    {
        var namesUser = element.TryGetProperty("username", out _)
            && element.TryGetProperty("id", out var id)
            && id.ValueKind == JsonValueKind.String
            && id.GetString() == userId;
        return new JsonObject(element.EnumerateObject().Select(property => KeyValuePair.Create<string, JsonNode?>(
            property.Name,
            (namesUser, property.Name) switch
            {
                (true, "username") => User.DeletedUsername,
                (true, "firstName") => User.DeletedFirstName,
                (true, "lastName") => User.DeletedLastName,
                _ => Renamed(property.Value, userId)
            })));
    }
}
