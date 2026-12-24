using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class DeletedPlaceSweeperTests : ApiTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public DeletedPlaceSweeperTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task A_deleted_boards_activity_and_former_readers_go_90_days_after_the_deletion()
    {
        var workspace = await CreateWorkspaceAsync("Team");
        var gone = await CreateBoardAsync(workspace.Id, "Old plans");
        await AddBoardMemberAsync(gone.Id, BoardRole.Normal);
        var goneList = await CreateListAsync(gone.Id, "Doing");
        await CreateCardAsync(goneList.Id, "Draft");
        await SeedEntriesAsync(workspace.Id, gone.Id, DeletedPlaceSweeper.BatchSize + 5);
        var live = await CreateBoardAsync(workspace.Id, "Roadmap");
        var liveList = await CreateListAsync(live.Id, "Next");
        var card = await CreateCardAsync(liveList.Id, "Scrapped");
        var moved = await CreateCardAsync(liveList.Id, "Parked");
        using (var move = await MoveCardAsync(moved.Id, goneList.Id))
        {
            Assert.Equal(HttpStatusCode.OK, move.StatusCode);
        }
        await SetCardArchivedAsync(card.Id, true);
        using (var deleted = await DeleteAsync($"/api/v1/cards/{card.Id}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        await SetBoardArchivedAsync(gone.Id, true);
        using (var deleted = await DeleteAsync($"/api/v1/boards/{gone.Id}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var before = await CountsAsync(workspace.Id, gone.Id, live.Id);
        Assert.True(before.Gone > DeletedPlaceSweeper.BatchSize);
        Assert.Equal(2, before.Readers);

        Time.Advance(DeletedPlaceSweeper.KeptAfterDeletion - Minute);
        Assert.Equal(0, await SweepAsync());
        Assert.Equal(before, await CountsAsync(workspace.Id, gone.Id, live.Id));

        Time.Advance(2 * Minute);
        Assert.Equal(1, await SweepAsync());
        Assert.Equal(before with { Gone = 1, Readers = 0 }, await CountsAsync(workspace.Id, gone.Id, live.Id));
        Assert.Equal(0, await SweepAsync());
    }

    private Task<int> SweepAsync() =>
        Services.GetRequiredService<DeletedPlaceSweeper>().SweepAsync(CancellationToken.None);

    private Task<Counts> CountsAsync(Guid workspaceId, Guid goneId, Guid liveId) =>
        FromDatabaseAsync(async database => new Counts(
            await database.ActivityEntries.CountAsync(e => e.BoardId == goneId),
            await database.FormerReaders.CountAsync(r => r.PlaceId == goneId),
            await database.ActivityEntries.CountAsync(e => e.BoardId == liveId || e.FromBoardId == liveId),
            await database.ActivityEntries.CountAsync(e => e.WorkspaceId == workspaceId && e.BoardId == null)));

    private Task SeedEntriesAsync(Guid workspaceId, Guid boardId, int count) =>
        FromDatabaseAsync(database =>
        {
            database.ActivityEntries.AddRange(Enumerable.Range(0, count).Select(_ => new ActivityEntry
            {
                Type = ActivityType.Comment,
                CreatedBy = ActorId,
                WorkspaceId = workspaceId,
                BoardId = boardId,
                Data = JsonDocument.Parse("{}"),
                Text = "Seeded"
            }));
            return database.SaveChangesAsync();
        });

    private sealed record Counts(int Gone, int Readers, int Live, int Workspace);
}
