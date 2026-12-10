using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

[Collection(ApiCollection.Name)]
public class CopyJobListTests : ApiTests
{
    private const string CopyJobsPath = "/api/v1/copy-jobs";

    public CopyJobListTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task The_list_holds_only_the_callers_jobs_newest_first()
    {
        var other = await CreateUserAsync();
        var older = await SeedFinishedAsync(ActorId, DateTime.UtcNow.AddMinutes(-2));
        var newer = await SeedFinishedAsync(ActorId, DateTime.UtcNow.AddMinutes(-1));
        await SeedFinishedAsync(other.Id, DateTime.UtcNow);

        Assert.Equal([newer, older], (await ListAsync()).Select(job => job.Id));
    }

    [Fact]
    public async Task The_list_stops_at_the_newest_100_jobs()
    {
        var start = DateTime.UtcNow.AddHours(-1);
        var ids = new List<Guid>();
        for (var i = 0; i < 101; i++)
        {
            ids.Add(await SeedFinishedAsync(ActorId, start.AddSeconds(i)));
        }

        var listed = (await ListAsync()).Select(job => job.Id).ToList();

        Assert.Equal(100, listed.Count);
        Assert.Equal(ids[100], listed[0]);
        Assert.DoesNotContain(ids[0], listed);
    }

    [Fact]
    public async Task Dismissing_a_finished_job_drops_it_from_the_list_and_the_single_read()
    {
        var kept = await SeedFinishedAsync(ActorId, DateTime.UtcNow.AddMinutes(-1));
        var dismissed = await SeedFinishedAsync(ActorId, DateTime.UtcNow);

        using (var response = await DeleteAsync(CopyJobPath(dismissed)))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        Assert.Equal([kept], (await ListAsync()).Select(job => job.Id));
        using var gone = await GetAsync(CopyJobPath(dismissed));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Dismissing_someone_elses_job_is_404_and_leaves_it_in_their_list()
    {
        var other = await CreateUserAsync();
        var theirs = await SeedFinishedAsync(other.Id, DateTime.UtcNow);

        using (var response = await DeleteAsync(CopyJobPath(theirs)))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var listed = await GetAsync(CopyJobsPath, other);
        Assert.Equal([theirs], (await listed.ReadEnvelope<List<CopyJobDto>>()).Data!.Select(job => job.Id));
    }

    [Fact]
    public async Task Dismissing_a_running_job_is_409_notFinished_and_keeps_it()
    {
        var id = await SeedAsync(ActorId, DateTime.UtcNow.AddDays(-1), CopyJobStatus.Queued, finishedAt: null);
        await FromServicesAsync(async services =>
        {
            await using var claim = await services.GetRequiredService<CopyJobClaims>()
                .TryClaimAsync(CancellationToken.None);
            Assert.Equal(id, claim?.Job.Id);

            using var response = await DeleteAsync(CopyJobPath(id));
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var error = Assert.Single((await response.ReadEnvelope<JsonElement>()).Errors!);
            Assert.Equal(ErrorCodes.NotFinished, error.Code);
            return true;
        });

        Assert.Contains(id, (await ListAsync()).Select(job => job.Id));
    }

    [Fact]
    public async Task A_list_copy_names_the_source_board_and_the_target_board()
    {
        var workspace = await CreateWorkspaceAsync("Design");
        var from = await CreateBoardAsync(workspace.Id, "Roadmap");
        var into = await CreateBoardAsync(workspace.Id, "Sprint 14");
        var list = await CreateListAsync(from.Id, "To do");

        var job = await CopyListAsync(list.Id, into.Id);

        Assert.Equal(list.Id, job.SourceId);
        Assert.Equal(from.Id, job.BoardId);
        Assert.Equal(into.Id, job.DestinationId);
        Assert.Equal((from.Id, into.Id), await ListedPlacesAsync(job.Id));
    }

    [Fact]
    public async Task A_board_copy_names_the_source_board_and_the_target_workspace()
    {
        var from = await CreateWorkspaceAsync("Design");
        var into = await CreateWorkspaceAsync("Marketing");
        var board = await CreateBoardAsync(from.Id, "Roadmap");

        var job = await CopyBoardAsync(board.Id, into.Id);

        Assert.Equal(board.Id, job.SourceId);
        Assert.Equal(board.Id, job.BoardId);
        Assert.Equal(into.Id, job.DestinationId);
        Assert.Equal((board.Id, into.Id), await ListedPlacesAsync(job.Id));
    }

    private async Task<(Guid BoardId, Guid DestinationId)> ListedPlacesAsync(Guid id)
    {
        var listed = Assert.Single(await ListAsync(), job => job.Id == id);
        return (listed.BoardId, listed.DestinationId);
    }

    private async Task<List<CopyJobDto>> ListAsync()
    {
        using var response = await GetAsync(CopyJobsPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadEnvelope<List<CopyJobDto>>()).Data!;
    }

    private Task<Guid> SeedFinishedAsync(Guid createdBy, DateTime createdAt) =>
        SeedAsync(createdBy, createdAt, CopyJobStatus.Succeeded, finishedAt: createdAt);

    private async Task<Guid> SeedAsync(Guid createdBy, DateTime createdAt, CopyJobStatus status, DateTime? finishedAt)
    {
        var id = Guid.NewGuid();
        await FromDatabaseAsync(async database =>
        {
            database.CopyJobs.Add(new CopyJob
            {
                Id = id,
                Kind = CopyJobKind.List,
                SourceId = Guid.NewGuid(),
                BoardId = Guid.NewGuid(),
                DestinationId = Guid.NewGuid(),
                Request = JsonSerializer.SerializeToDocument(new { boardId = Guid.NewGuid() }),
                Status = status,
                CreatedAt = createdAt,
                CreatedBy = createdBy,
                FinishedAt = finishedAt
            });

            return await database.SaveChangesAsync();
        });

        return id;
    }
}
