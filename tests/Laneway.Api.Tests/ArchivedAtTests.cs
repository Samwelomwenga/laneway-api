using System.Net;
using System.Text.Json;
using Xunit;

namespace Laneway.Api.Tests;

[Collection(ApiCollection.Name)]
public class ArchivedAtTests : ApiTests
{
    public ArchivedAtTests(TestStack stack) : base(stack)
    {
    }

    [Theory]
    [InlineData("board")]
    [InlineData("list")]
    [InlineData("card")]
    [InlineData("checklist")]
    public async Task Archiving_stamps_archivedAt_once_and_restoring_clears_it(string item)
    {
        var path = await NewItemPathAsync(item);

        var open = await ReadAsync(path);
        Assert.False(open.GetProperty("isArchived").GetBoolean());
        Assert.Equal(JsonValueKind.Null, open.GetProperty("archivedAt").ValueKind);

        var before = DateTime.UtcNow.AddSeconds(-1);
        await SetAsync(path, true);
        var archived = await ReadAsync(path);
        Assert.True(archived.GetProperty("isArchived").GetBoolean());
        var archivedAt = archived.GetProperty("archivedAt").GetDateTime();
        Assert.InRange(archivedAt, before, DateTime.UtcNow.AddSeconds(1));

        await SetAsync(path, true);
        Assert.Equal(archivedAt, (await ReadAsync(path)).GetProperty("archivedAt").GetDateTime());

        await SetAsync(path, false);
        var restored = await ReadAsync(path);
        Assert.False(restored.GetProperty("isArchived").GetBoolean());
        Assert.Equal(JsonValueKind.Null, restored.GetProperty("archivedAt").ValueKind);
    }

    private async Task<string> NewItemPathAsync(string item)
    {
        var workspace = await CreateWorkspaceAsync("Design");
        var board = await CreateBoardAsync(workspace.Id, "Roadmap");
        if (item == "board")
        {
            return $"/api/v1/boards/{board.Id}";
        }

        var list = await CreateListAsync(board.Id, "To do");
        if (item == "list")
        {
            return $"/api/v1/lists/{list.Id}";
        }

        var card = await CreateCardAsync(list.Id, "Write the brief");
        if (item == "card")
        {
            return $"/api/v1/cards/{card.Id}";
        }

        var checklist = await CreateChecklistAsync(card.Id, "Ship");
        return $"/api/v1/checklists/{checklist.Id}";
    }

    private async Task<JsonElement> ReadAsync(string path)
    {
        using var response = await GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadEnvelope<JsonElement>()).Data;
    }

    private async Task SetAsync(string path, bool value)
    {
        using var response = await PutAsync($"{path}/archived", new { value });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}
