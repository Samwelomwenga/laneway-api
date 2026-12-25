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

    [Fact]
    public async Task A_deleted_workspaces_own_activity_and_former_readers_go_90_days_after_the_deletion()
    {
        var gone = await CreateWorkspaceAsync("Old team");
        await AddWorkspaceMemberAsync(gone.Id, WorkspaceRole.Normal);
        var kept = await CreateWorkspaceAsync("New team");
        var board = await CreateBoardAsync(gone.Id, "Roadmap");
        using (var move = await MoveBoardAsync(board.Id, kept.Id))
        {
            Assert.Equal(HttpStatusCode.OK, move.StatusCode);
        }

        using (var deleted = await DeleteAsync($"/api/v1/workspaces/{gone.Id}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var before = await WorkspaceCountsAsync(gone.Id, board.Id);
        Assert.Equal(2, before.Readers);
        Assert.True(before.Workspace > 0);
        Assert.True(before.MovedBoard > 0);

        Time.Advance(DeletedPlaceSweeper.KeptAfterDeletion - Minute);
        Assert.Equal(0, await SweepAsync());
        Assert.Equal(before, await WorkspaceCountsAsync(gone.Id, board.Id));

        Time.Advance(2 * Minute);
        Assert.Equal(1, await SweepAsync());
        Assert.Equal(before with { Workspace = 0, Readers = 0 }, await WorkspaceCountsAsync(gone.Id, board.Id));
    }

    [Fact]
    public async Task Places_the_purge_deletes_go_90_days_after_the_purge()
    {
        var leaver = await CreateUserAsync();
        using var created = await PostAsync("/api/v1/workspaces", new { name = "Solo", visibility = "Private" }, leaver);
        var solo = (await created.ReadEnvelope<WorkSpaceDto>()).Data!.Id;
        using var board = await PostAsync(BoardsPath(solo), new { name = "Notes", visibility = "Workspace" }, leaver);
        var boardId = (await board.ReadEnvelope<BoardDto>()).Data!.Id;
        using (var request = await PostAsync("/api/v1/auth/delete-user", new { password = TestUser.Password }, leaver))
        {
            Assert.Equal(HttpStatusCode.NoContent, request.StatusCode);
        }

        Time.Advance(User.DeletionWindow + Minute);
        Assert.Equal(1, await Services.GetRequiredService<AccountPurger>().PurgeAsync(CancellationToken.None));
        var places = new[] { solo, boardId };
        Task<(int Entries, int Readers)> LeftAsync() => FromDatabaseAsync(async database => (
            await database.ActivityEntries.CountAsync(e => e.WorkspaceId == solo),
            await database.FormerReaders.CountAsync(r => places.Contains(r.PlaceId))));
        var before = await LeftAsync();
        Assert.True(before.Entries > 0);
        Assert.Equal(2, before.Readers);

        Time.Advance(DeletedPlaceSweeper.KeptAfterDeletion - Minute);
        Assert.Equal(0, await SweepAsync());
        Time.Advance(2 * Minute);
        Assert.Equal(2, await SweepAsync());
        Assert.Equal((0, 0), await LeftAsync());
    }

    private Task<int> SweepAsync() =>
        Services.GetRequiredService<DeletedPlaceSweeper>().SweepAsync(CancellationToken.None);

    private Task<Counts> CountsAsync(Guid workspaceId, Guid goneId, Guid liveId) =>
        FromDatabaseAsync(async database => new Counts(
            await database.ActivityEntries.CountAsync(e => e.BoardId == goneId),
            await database.FormerReaders.CountAsync(r => r.PlaceId == goneId),
            await database.ActivityEntries.CountAsync(e => e.BoardId == liveId || e.FromBoardId == liveId),
            await database.ActivityEntries.CountAsync(e => e.WorkspaceId == workspaceId && e.BoardId == null)));

    private Task<WorkspaceCounts> WorkspaceCountsAsync(Guid workspaceId, Guid movedBoardId) =>
        FromDatabaseAsync(async database => new WorkspaceCounts(
            await database.ActivityEntries.CountAsync(e => e.WorkspaceId == workspaceId && e.BoardId == null),
            await database.FormerReaders.CountAsync(r => r.PlaceId == workspaceId),
            await database.ActivityEntries.CountAsync(e => e.BoardId == movedBoardId)));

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

    private sealed record WorkspaceCounts(int Workspace, int Readers, int MovedBoard);
}
