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
