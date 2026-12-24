using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Laneway.Api.Tests;

public class ErasureWorkerTests : ApiTests
{
    private const string Category = "Laneway.Api.ErasureWorker";

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public ErasureWorkerTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task A_brevo_failure_never_holds_up_the_scrub_and_the_log_delete_retries_until_it_lands()
    {
        var leaver = await CreateUserAsync();
        Brevo.Answer(HttpStatusCode.InternalServerError, BrevoAnswer.NetworkError);

        await PurgeAsync(leaver);

        Assert.Equal(string.Empty, await FromDatabaseAsync(database => database.Users.IgnoreQueryFilters()
            .Where(u => u.Id == leaver.Id)
            .Select(u => u.Email)
            .SingleAsync()));
        Assert.Equal("500", (await AwaitLogsAsync("BrevoLogDeleteRetrying", 1))[^1].GetStructuredStateValue("Status"));
        AdvanceErasures(Minute);
        Assert.Null((await AwaitLogsAsync("BrevoLogDeleteRetrying", 2))[^1].GetStructuredStateValue("Status"));
        AdvanceErasures(10 * Minute);

        Assert.Equal(HttpStatusCode.NoContent, (await Brevo.AwaitLogDeleteAsync(leaver.User.Email, 3)).Status);
        Assert.Equal("3", (await AwaitLogsAsync("BrevoLogsDeleted", 1))[^1].GetStructuredStateValue("Attempts"));
        Assert.False(await FromDatabaseAsync(database => database.BrevoLogDeletes.AnyAsync()));
        Assert.All(Brevo.LogDeletes, delete => Assert.Equal(ApiFactory.BrevoApiKey, delete.ApiKey));
        Assert.DoesNotContain(
            Logs().Where(log => log.Category == Category),
            log => log.Message.Contains(leaver.User.Email, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_log_delete_still_failing_after_30_days_is_dropped_with_a_warning()
    {
        var leaver = await CreateUserAsync();
        Brevo.Answer(HttpStatusCode.ServiceUnavailable);

        await PurgeAsync(leaver);
        await AwaitLogsAsync("BrevoLogDeleteRetrying", 1);
        AdvanceErasures(BrevoLogDelete.GiveUpAfter + Minute);

        var abandoned = Assert.Single(await AwaitLogsAsync("BrevoLogDeleteAbandoned", 1));
        Assert.Equal((Category, LogLevel.Warning, "1"), (abandoned.Category, abandoned.Level, abandoned.GetStructuredStateValue("Attempts")));
        Assert.DoesNotContain(leaver.User.Email, abandoned.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Single(Brevo.LogDeletes);
        Assert.False(await FromDatabaseAsync(database => database.BrevoLogDeletes.AnyAsync()));
    }

    private async Task PurgeAsync(TestUser user)
    {
        var date = StoredNow();
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, date)));
        Time.Advance(Minute);
        Assert.Equal(1, await Services.GetRequiredService<AccountPurger>().PurgeAsync(CancellationToken.None));
    }

    private void AdvanceErasures(TimeSpan by)
    {
        Time.Advance(by);
        Services.GetRequiredService<ErasureSignal>().Poke();
    }
}
