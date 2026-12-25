using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class ErasureLedgerTests : ApiTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public ErasureLedgerTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Requests_and_cancels_reach_the_ledger_through_a_failed_write_and_leave_it_after_90_days()
    {
        var user = await CreateUserAsync();
        Ledger.Fail(1);

        await RequestDeletionAsync(user);
        await AwaitLogsAsync("LedgerWriteRetrying", 1);
        AdvanceErasures(Minute);
        var requested = Assert.Single(await Ledger.AwaitAsync(objects => objects.Count == 1, "the request"));
        await CancelDeletionAsync(user);
        var cancelled = (await Ledger.AwaitAsync(objects => objects.Count == 2, "the cancel"))[^1];

        Assert.Equal((user.Id, LedgerEventKind.Requested), (requested.UserId, requested.Kind));
        Assert.Equal((user.Id, LedgerEventKind.Cancelled, requested.DeletionDate), (cancelled.UserId, cancelled.Kind, cancelled.DeletionDate));
        Assert.False(await FromDatabaseAsync(database => database.LedgerWrites.AnyAsync()));

        AdvanceErasures(LedgerWrite.KeepFor - Minute / 2);
        Assert.Equal("1", (await AwaitLogsAsync("LedgerExpired", 1))[^1].GetStructuredStateValue("Removed"));
        Assert.Equal(cancelled, Assert.Single(Ledger.Objects));
        AdvanceErasures(TimeSpan.FromHours(1) + Minute);
        await Ledger.AwaitAsync(objects => objects.Count == 0, "nothing");
    }

    [Fact]
    public async Task The_first_purge_after_a_restore_brings_back_a_lost_request_and_a_lost_cancel()
    {
        var leaver = await CreateUserAsync();
        var stayer = await CreateUserAsync();
        var waiter = await CreateUserAsync();
        await RequestDeletionAsync(stayer);
        var backedUpDate = await DeletionDateAsync(stayer);
        Time.Advance(Minute);
        await RequestDeletionAsync(leaver);
        await CancelDeletionAsync(stayer);
        await Ledger.AwaitAsync(objects => objects.Count == 3, "both requests and the cancel");
        var requestedDate = await DeletionDateAsync(leaver);

        await FromDatabaseAsync(async database =>
        {
            await database.Users.Where(u => u.Id == leaver.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, (DateTime?)null));
            await database.Users.Where(u => u.Id == stayer.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, backedUpDate));
            return await database.LedgerWrites.ExecuteDeleteAsync();
        });
        await RequestDeletionAsync(waiter);
        await Ledger.AwaitAsync(objects => objects.Count == 4, "the waiter's request");
        Ledger.Fail(int.MaxValue);
        await CancelDeletionAsync(waiter);
        await AwaitLogsAsync("LedgerWriteRetrying", 1);
        Time.Advance(User.DeletionWindow - Minute / 2);
        Ledger.FailReads(1);

        Assert.Equal(0, await PurgeAsync());
        Assert.Single(LogsOf("Laneway.Api.AccountPurger", "LedgerReplayFailed"));
        Assert.Equal(backedUpDate, await DeletionDateAsync(stayer));
        Assert.Equal(0, await PurgeAsync());

        Assert.Equal(
            (requestedDate, (DateTime?)null, (DateTime?)null),
            (await DeletionDateAsync(leaver), await DeletionDateAsync(stayer), await DeletionDateAsync(waiter)));
        var replayed = Assert.Single(LogsOf("Laneway.Api.AccountPurger", "LedgerReplayed"));
        Assert.Equal(("5", "2"), (replayed.GetStructuredStateValue("Events"), replayed.GetStructuredStateValue("Applied")));
        Time.Advance(Minute);
        Assert.Equal(1, await PurgeAsync());
        Assert.Single(LogsOf("Laneway.Api.AccountPurger", "LedgerReplayed"));
    }

    private Task<int> PurgeAsync() =>
        Services.GetRequiredService<AccountPurger>().PurgeAsync(CancellationToken.None);

    private Task<DateTime?> DeletionDateAsync(TestUser user) =>
        FromDatabaseAsync(database => database.Users.IgnoreQueryFilters()
            .Where(u => u.Id == user.Id).Select(u => u.DeletionDate).SingleAsync());

    private async Task RequestDeletionAsync(TestUser user)
    {
        using var response = await PostAsync("/api/v1/auth/delete-user", new { password = TestUser.Password }, user);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private async Task CancelDeletionAsync(TestUser user)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Post, "/api/v1/auth/cancel-deletion", await StartSessionAsync(user.Id));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private void AdvanceErasures(TimeSpan by)
    {
        Time.Advance(by);
        Services.GetRequiredService<ErasureSignal>().Poke();
    }
}
