using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace Laneway.Api.Tests;

public class ActivityUserIdsTests : ApiTests
{
    public ActivityUserIdsTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Each_entry_lists_its_actor_and_member_once_and_the_lookup_uses_the_index()
    {
        var workspace = await CreateWorkspaceAsync("Design");
        var member = await AddWorkspaceMemberAsync(workspace.Id, WorkspaceRole.Normal);
        using var left = await DeleteAsync($"{WorkspaceMembersPath(workspace.Id)}/{member.Id}", member);
        Assert.Equal(HttpStatusCode.NoContent, left.StatusCode);

        var entries = await FromDatabaseAsync(database => database.ActivityEntries
            .Where(entry => entry.WorkspaceId == workspace.Id)
            .OrderBy(entry => entry.CreatedAt)
            .Select(entry => new { entry.Type, entry.UserIds })
            .ToListAsync());
        var naming = await FromDatabaseAsync(database => database.ActivityEntries
            .Where(entry => entry.UserIds.Contains(member.Id))
            .Select(entry => entry.Type)
            .ToListAsync());
        var plan = await FromDatabaseAsync(database => ExplainAsync(
            database, database.ActivityEntries.Where(entry => entry.UserIds.Contains(member.Id))));

        Assert.Equal(
            [
                (ActivityType.CreateWorkspace, $"{ActorId}"),
                (ActivityType.AddMember, $"{ActorId},{member.Id}"),
                (ActivityType.RemoveMember, $"{member.Id}")
            ],
            entries.Select(entry => (entry.Type, string.Join(',', entry.UserIds))));
        Assert.Equal([ActivityType.AddMember, ActivityType.RemoveMember], naming.Order());
        Assert.Contains("IX_ActivityEntries_UserIds", plan, StringComparison.Ordinal);
    }

    private static async Task<string> ExplainAsync<T>(ApplicationDbContext database, IQueryable<T> query)
    {
        await database.Database.OpenConnectionAsync();
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off");
        await using var command = query.CreateDbCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "EXPLAIN " + command.CommandText;
        List<string> lines = [];
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            lines.Add(reader.GetString(0));
        }

        return string.Join('\n', lines);
    }
}
