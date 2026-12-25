using System.Net;
using Xunit;

namespace Laneway.Api.Tests;

public class AccountDeletionTests : ApiTests
{
    public AccountDeletionTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Deleting_the_only_admin_of_places_with_other_members_is_409_per_place()
    {
        var workspace = await CreateWorkspaceAsync("Design");
        var board = await CreateBoardAsync(workspace.Id, "Roadmap");
        await AddWorkspaceMemberAsync(workspace.Id, WorkspaceRole.Normal);
        await AddBoardMemberAsync(board.Id, BoardRole.Observer);

        using var response = await DeleteUserAsync(ActorUser);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var errors = await response.ReadErrors();
        Assert.Equal(
            [("workspaces", ErrorCodes.LastAdmin), ("boards", ErrorCodes.LastAdmin)],
            errors.Select(error => (error.Field, error.Code)));
        Assert.Contains("'Design'", errors[0].Message, StringComparison.Ordinal);
        Assert.Contains("'Roadmap'", errors[1].Message, StringComparison.Ordinal);
        using var stillHere = await GetAsync("/api/v1/profile");
        Assert.Equal(HttpStatusCode.OK, stillHere.StatusCode);
    }

    [Fact]
    public async Task Being_the_only_member_does_not_block_a_deletion_request_and_the_place_keeps_them()
    {
        var workspace = await CreateWorkspaceAsync("Solo");
        var board = await CreateBoardAsync(workspace.Id, "Notes");

        using var response = await DeleteUserAsync(ActorUser);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var left = await FromDatabaseAsync(database => Task.FromResult((
            database.Boards.Any(found => found.Id == board.Id),
            database.WorkspaceMembers.Count(member => member.WorkspaceId == workspace.Id),
            database.BoardMembers.Count(member => member.BoardId == board.Id))));
        Assert.Equal((true, 1, 1), left);
    }

    [Fact]
    public async Task The_preview_names_the_date_and_every_place_that_goes_or_blocks_and_schedules_nothing()
    {
        var solo = await CreateWorkspaceAsync("Solo");
        var design = await CreateWorkspaceAsync("Design");
        var roadmap = await CreateBoardAsync(design.Id, "Roadmap");
        await AddWorkspaceMemberAsync(design.Id, WorkspaceRole.Normal);
        await AddBoardMemberAsync(roadmap.Id, BoardRole.Observer);

        using var response = await GetAsync("/api/v1/auth/deletion-preview");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var facts = (await response.ReadEnvelope<DeleteRequestDto>()).Data!;
        Assert.Equal((ActorUser.User.Email, StoredNow() + TimeSpan.FromDays(14)), (facts.Email, facts.DeletionDate));
        Assert.Equal([new PlaceDto(solo.Id, "Solo")], facts.SoleMemberWorkspaces);
        Assert.Equal([new PlaceDto(design.Id, "Design")], facts.SoleAdminWorkspaces);
        Assert.Equal([new PlaceDto(roadmap.Id, "Roadmap")], facts.SoleAdminBoards);
        using var profile = await GetAsync("/api/v1/profile");
        Assert.Null((await profile.ReadEnvelope<UserDto>()).Data!.DeletionDate);
    }

    private Task<HttpResponseMessage> DeleteUserAsync(TestUser user) =>
        PostAsync("/api/v1/auth/delete-user", new { password = TestUser.Password }, user);
}
