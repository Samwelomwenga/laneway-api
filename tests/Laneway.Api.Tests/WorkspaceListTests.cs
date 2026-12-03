using System.Net;
using System.Text.Json;
using Xunit;

namespace Laneway.Api.Tests;

[Collection(ApiCollection.Name)]
public class WorkspaceListTests : ApiTests
{
    public WorkspaceListTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Without_a_sort_the_oldest_workspace_comes_first()
    {
        await CreateWorkspacesAsync("First", "Second", "Third");

        Assert.Equal(["First", "Second", "Third"], await NamesAsync(""));
    }

    [Fact]
    public async Task Sort_by_createdAt_puts_the_oldest_first()
    {
        await CreateWorkspacesAsync("First", "Second", "Third");

        Assert.Equal(["First", "Second", "Third"], await NamesAsync("sort=createdAt"));
    }

    [Fact]
    public async Task Sort_by_minus_createdAt_puts_the_newest_first()
    {
        await CreateWorkspacesAsync("First", "Second", "Third");

        Assert.Equal(["Third", "Second", "First"], await NamesAsync("sort=-createdAt"));
    }

    [Fact]
    public async Task Paging_and_search_work_in_newest_first_order()
    {
        await CreateWorkspacesAsync("Design 1", "Ops", "Design 2", "Design 3");

        using var response = await GetAsync("/api/v1/workspaces?sort=-createdAt&searchTerm=design&pageSize=2&pageNumber=1");

        var page = await response.ReadPage<WorkSpaceDto>();
        Assert.Equal(["Design 3", "Design 2"], page.Entries.Select(entry => entry.Name));
        Assert.Equal(3, page.Pagination.TotalCount);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("updatedAt")]
    [InlineData("+createdAt")]
    public async Task Any_other_sort_is_unknownValue(string sort)
    {
        using var response = await GetAsync($"/api/v1/workspaces?sort={Uri.EscapeDataString(sort)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = Assert.Single(await response.ReadErrors());
        Assert.Equal("sort", error.Field);
        Assert.Equal(ErrorCodes.UnknownValue, error.Code);
    }

    [Fact]
    public async Task The_openapi_document_lists_sort_on_the_workspace_list()
    {
        using var response = await SendAnonymousAsync(HttpMethod.Get, "/openapi/v1.json", null);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var list = document.RootElement.GetProperty("paths").EnumerateObject()
            .Single(path => string.Equals(path.Name, "/api/v1/workspaces", StringComparison.OrdinalIgnoreCase));
        var names = list.Value.GetProperty("get").GetProperty("parameters").EnumerateArray()
            .Select(parameter => parameter.GetProperty("name").GetString());
        Assert.Contains("Sort", names);
    }

    private async Task CreateWorkspacesAsync(params string[] names)
    {
        foreach (var name in names)
        {
            await CreateWorkspaceAsync(name);
        }
    }

    private async Task<List<string>> NamesAsync(string query)
    {
        using var response = await GetAsync($"/api/v1/workspaces?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.ReadPage<WorkSpaceDto>();
        return page.Entries.Select(entry => entry.Name).ToList();
    }
}
