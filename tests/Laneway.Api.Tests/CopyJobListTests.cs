using System.Net;
using System.Text.Json;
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

    private async Task<List<CopyJobDto>> ListAsync()
    {
        using var response = await GetAsync(CopyJobsPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadEnvelope<List<CopyJobDto>>()).Data!;
    }

    private async Task<Guid> SeedFinishedAsync(Guid createdBy, DateTime createdAt)
    {
        var id = Guid.NewGuid();
        await FromDatabaseAsync(async database =>
        {
            database.CopyJobs.Add(new CopyJob
            {
                Id = id,
                Kind = CopyJobKind.List,
                SourceId = Guid.NewGuid(),
                Request = JsonSerializer.SerializeToDocument(new { boardId = Guid.NewGuid() }),
                Status = CopyJobStatus.Succeeded,
                CreatedAt = createdAt,
                CreatedBy = createdBy,
                FinishedAt = createdAt
            });

            return await database.SaveChangesAsync();
        });

        return id;
    }
}
