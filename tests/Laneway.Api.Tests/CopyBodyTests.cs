using System.Net;
using Xunit;

namespace Laneway.Api.Tests;

public class CopyBodyTests : ApiTests
{
    public CopyBodyTests(TestStack stack) : base(stack)
    {
    }

    [Theory]
    [InlineData("boards", "workspaceId")]
    [InlineData("lists", "boardId")]
    [InlineData("cards", "listId")]
    public async Task The_body_is_read_before_the_source_is_looked_up(string route, string destination)
    {
        using var response = await PostAsync($"/api/v1/{route}/{Guid.NewGuid()}/copies", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = Assert.Single(await response.ReadErrors());
        Assert.Equal(destination, error.Field);
        Assert.Equal(ErrorCodes.Required, error.Code);
    }

    [Fact]
    public async Task An_unknown_keep_value_is_unknownValue_on_its_index()
    {
        var board = await CreateBoardAsync((await CreateWorkspaceAsync("Design")).Id, "Roadmap");
        var list = await CreateListAsync(board.Id, "Doing");
        var source = await CreateCardAsync(list.Id, "Write the brief");

        using var response = await SendCardCopyAsync(
            source.Id, new { listId = list.Id, keep = new[] { "labels", "comments" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = Assert.Single(await response.ReadErrors());
        Assert.Equal("keep[1]", error.Field);
        Assert.Equal(ErrorCodes.UnknownValue, error.Code);
    }
}
