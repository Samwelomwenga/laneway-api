using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleConfirmationTests : GoogleFlowTests
{
    public GoogleConfirmationTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task A_mark_works_once_and_only_for_5_minutes()
    {
        await MarkAsync(ActorUser.SessionId);

        Time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        Assert.True(await SpendAsync(ActorUser.SessionId));
        Assert.False(await SpendAsync(ActorUser.SessionId));

        await MarkAsync(ActorUser.SessionId);
        Time.Advance(TimeSpan.FromMinutes(5));
        Assert.False(await SpendAsync(ActorUser.SessionId));
    }

    [Fact]
    public async Task Two_actions_at_once_spend_one_mark_between_them()
    {
        await MarkAsync(ActorUser.SessionId);
        await using var first = Services.CreateAsyncScope();
        var database = first.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        Assert.True(await GoogleConfirmation.TrySpendAsync(database, ActorUser.SessionId, StoredNow()));

        var second = SpendAsync(ActorUser.SessionId);
        await WaitForLockWaitAsync();
        await transaction.CommitAsync();

        Assert.False(await second);
    }

    private Task<bool> SpendAsync(Guid sessionId) =>
        FromDatabaseAsync(database => GoogleConfirmation.TrySpendAsync(database, sessionId, StoredNow()));

    private Task MarkAsync(Guid sessionId) =>
        FromDatabaseAsync(database => database.Sessions
            .Where(s => s.Id == sessionId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.GoogleConfirmedAt, StoredNow())));
}
