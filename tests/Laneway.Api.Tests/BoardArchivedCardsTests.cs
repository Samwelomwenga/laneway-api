using System.Net;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Laneway.Api.Tests;

[Collection(ApiCollection.Name)]
public class BoardArchivedCardsTests : ApiTests
{
    public BoardArchivedCardsTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Archived_cards_from_every_open_list_come_back_newest_archived_first()
    {
        var board = await NewBoardAsync();
        var todo = await CreateListAsync(board.Id, "To do");
        var done = await CreateListAsync(board.Id, "Done");
        var first = await CreateCardAsync(todo.Id, "Write the brief");
        var second = await CreateCardAsync(done.Id, "Ship it");
        await CreateCardAsync(todo.Id, "Still open");
        await SetCardArchivedAsync(first.Id, true);
        await SetCardArchivedAsync(second.Id, true);

        var page = await ArchivedAsync(board.Id);

        Assert.Equal([second.Id, first.Id], page.Entries.Select(card => card.Id));
        Assert.Equal([done.Id, todo.Id], page.Entries.Select(card => card.ListId));
        Assert.All(page.Entries, card => Assert.True(card.IsArchived));
        Assert.Equal(2, page.Pagination.TotalCount);
    }

    [Fact]
    public async Task A_card_in_an_archived_list_comes_back_once_the_list_is_restored()
    {
        var board = await NewBoardAsync();
        var list = await CreateListAsync(board.Id, "To do");
        var card = await CreateCardAsync(list.Id, "Write the brief");
        await SetCardArchivedAsync(card.Id, true);
        await SetListArchivedAsync(list.Id, true);

        Assert.Empty((await ArchivedAsync(board.Id)).Entries);

        await SetListArchivedAsync(list.Id, false);
        Assert.Equal([card.Id], (await ArchivedAsync(board.Id)).Entries.Select(found => found.Id));
    }

    [Theory]
    [InlineData("archived=Exclude")]
    [InlineData("archived=Include")]
    [InlineData("")]
    public async Task Any_archived_value_but_Only_is_400_outOfRange(string query)
    {
        var board = await NewBoardAsync();

        using var response = await GetAsync($"/api/v1/boards/{board.Id}/cards?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = Assert.Single((await response.ReadEnvelope<object>()).Errors!);
        Assert.Equal(("archived", ErrorCodes.OutOfRange), (error.Field, error.Code));
    }

    [Fact]
    public async Task SearchTerm_matches_title_or_description()
    {
        var board = await NewBoardAsync();
        var list = await CreateListAsync(board.Id, "To do");
        var titled = await CreateCardAsync(list.Id, "Release notes");
        var described = await CreateCardAsync(list.Id, "Write the brief");
        var other = await CreateCardAsync(list.Id, "Book the room");
        using (var response = await PutAsync($"/api/v1/cards/{described.Id}",
            new { title = "Write the brief", isDueComplete = false, description = "Covers the release" }))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        foreach (var card in new[] { titled, described, other })
        {
            await SetCardArchivedAsync(card.Id, true);
        }

        var page = await ArchivedAsync(board.Id, "&searchTerm=RELEASE");

        Assert.Equal([described.Id, titled.Id], page.Entries.Select(card => card.Id));
    }

    [Fact]
    public async Task Pages_stay_stable_when_cards_share_an_archive_time()
    {
        var board = await NewBoardAsync();
        var list = await CreateListAsync(board.Id, "To do");
        var ids = new List<Guid>();
        foreach (var title in new[] { "One", "Two", "Three" })
        {
            var card = await CreateCardAsync(list.Id, title);
            await SetCardArchivedAsync(card.Id, true);
            ids.Add(card.Id);
        }
        var shared = DateTime.UtcNow.AddMinutes(-5);
        await FromDatabaseAsync(database => database.Cards
            .Where(card => ids.Contains(card.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(card => card.ArchivedAt, shared)));

        var paged = new List<Guid>();
        for (var number = 1; number <= 3; number++)
        {
            var page = await ArchivedAsync(board.Id, $"&pageSize=1&pageNumber={number}");
            Assert.Equal(3, page.Pagination.TotalCount);
            paged.Add(Assert.Single(page.Entries).Id);
        }

        Assert.Equal(ids.OrderDescending(), paged);
    }

    [Fact]
    public async Task A_caller_who_cannot_read_the_board_gets_its_404()
    {
        var board = await NewBoardAsync();
        var stranger = await CreateUserAsync();

        using var cards = await GetAsync($"/api/v1/boards/{board.Id}/cards?archived=Only", stranger);
        using var read = await GetAsync($"/api/v1/boards/{board.Id}", stranger);

        Assert.Equal(HttpStatusCode.NotFound, cards.StatusCode);
        Assert.Equal(
            (await read.ReadEnvelope<object>()).Message,
            (await cards.ReadEnvelope<object>()).Message);
    }

    private async Task<BoardDto> NewBoardAsync() =>
        await CreateBoardAsync((await CreateWorkspaceAsync("Design")).Id, "Roadmap", BoardVisibility.Private);

    private async Task<ApiPage<CardDto>> ArchivedAsync(Guid boardId, string extra = "")
    {
        using var response = await GetAsync($"/api/v1/boards/{boardId}/cards?archived=Only{extra}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadPage<CardDto>();
    }
}
