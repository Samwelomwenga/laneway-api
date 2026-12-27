using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleConfirmationTests : GoogleFlowTests
{
    private const string Confirm = "/api/v1/auth/google/confirm";

    public GoogleConfirmationTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task A_confirmation_replaces_the_session_and_marks_only_the_new_one()
    {
        var (user, refresh) = await SignUpWithGoogleOnlyAsync();
        var old = SessionOf(user.AccessToken);
        Time.Advance(TimeSpan.FromDays(1));

        using var start = await StartConfirmAsync(await IssueAccessTokenAsync(user), "Email");
        Assert.Equal(600, MaxAge(FlowCookie(start)));
        using var finish = await FinishConfirmAsync(start, await UrlOfAsync(start), Subject, refresh);

        Assert.Equal($"{ApiFactory.AllowedOrigin}/settings/email?googleConfirmed=1", finish.Headers.Location!.AbsoluteUri);
        AssertFlowCleared(finish);
        Assert.StartsWith("lnw_rt_", SetCookie(finish, AuthCookies.Refresh).Split('=', 2)[1], StringComparison.Ordinal);
        var access = SetCookie(finish, AuthCookies.Access).Split(';')[0].Split('=', 2)[1];
        var confirmed = await SessionAsync(SessionOf(access));
        Assert.Equal(
            (user.User.Id, StoredNow(), StoredNow() + TimeSpan.FromDays(30)),
            (confirmed.UserId, confirmed.GoogleConfirmedAt, confirmed.ExpiresAt));
        var replaced = await SessionAsync(old);
        Assert.Equal((SessionEndReason.Replaced, null), (replaced.EndReason, replaced.GoogleConfirmedAt));
        Assert.False(await SpendAsync(old));
        Assert.True(await SpendAsync(confirmed.Id));
        Assert.Contains(
            LogsOf(AuthLog.Category, "GoogleConfirmed"),
            log => log.GetStructuredStateValue("sid") == confirmed.Id.ToString());
        AssertNothingFromGoogleLogged();
    }

    [Fact]
    public async Task A_confirmation_starts_only_for_a_user_with_no_password_who_passes_the_csrf_check()
    {
        using (var hasPassword = await StartConfirmAsync(ActorUser.AccessToken, "Email"))
        {
            Assert.Equal(HttpStatusCode.Conflict, hasPassword.StatusCode);
            Assert.Equal(ErrorCodes.HasPassword, Assert.Single(await hasPassword.ReadErrors()).Code);
            Assert.False(hasPassword.Headers.Contains("Set-Cookie"));
        }

        await RemovePasswordAsync(ActorId);
        using (var forged = await SendWithTokenAsync(
            HttpMethod.Post, Confirm, ActorUser.AccessToken, new { returnTo = "Email" }))
        {
            Assert.Equal(ErrorCodes.CsrfRejected, Assert.Single(await forged.ReadErrors()).Code);
        }

        using (var elsewhere = await StartConfirmAsync(ActorUser.AccessToken, "https://evil.example"))
        {
            Assert.Equal(ErrorCodes.UnknownValue, Assert.Single(await elsewhere.ReadErrors()).Code);
        }

        Google.Unreachable = true;
        using var offline = await StartConfirmAsync(ActorUser.AccessToken, "Email");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, offline.StatusCode);
        Assert.Equal(ErrorCodes.GoogleUnavailable, Assert.Single(await offline.ReadErrors()).Code);
        AssertRefusedFor("googleUnavailable", ActorId);
    }

    [Fact]
    public async Task A_failed_confirmation_returns_to_its_place_and_keeps_the_session()
    {
        const string leave = ApiFactory.AllowedOrigin + "/settings/leave?googleError=";
        var (user, refresh) = await SignUpWithGoogleOnlyAsync();
        using var start = await StartConfirmAsync(user.AccessToken, "Leave");
        var url = await UrlOfAsync(start);
        var state = StateOf(url);
        var cookies = $"{AuthCookies.Refresh}={refresh}";

        using (var wrongAccount = await FinishConfirmAsync(start, url, "another-google-sub", refresh))
        {
            AssertFailed(wrongAccount, leave + "wrongAccount");
            AssertRefusedFor("wrongAccount", user.User.Id);
        }

        using (var cancelled = await CallBackAsync(start, $"error=access_denied&state={state}", cookies))
        {
            AssertFailed(cancelled, leave + "cancelled");
            Assert.Equal(
                user.User.Id.ToString(),
                LogsOf(AuthLog.Category, "GoogleFlowFailed")[^1].GetStructuredStateValue("sub"));
        }

        using (var badCode = await CallBackAsync(start, $"code=made-up&state={state}", cookies))
        {
            AssertFailed(badCode, leave + "failed");
        }

        Assert.Null((await SessionAsync(SessionOf(user.AccessToken))).EndedAt);
        for (var request = 0; request < 17; request++)
        {
            using var _ = await GetAsBrowserAsync("start");
        }

        using var limited = await FinishConfirmAsync(start, url, Subject, refresh);
        AssertFailed(limited, leave + "tooManyRequests");
        using var limitedStart = await GetAsBrowserAsync("start", FlowCookie(start).Split(';')[0]);
        Assert.Equal(
            $"{ApiFactory.AllowedOrigin}/sign-in?googleError=tooManyRequests", limitedStart.Headers.Location!.AbsoluteUri);
    }

    [Fact]
    public async Task Only_the_live_session_that_asked_can_finish_a_confirmation()
    {
        var (user, refresh) = await SignUpWithGoogleOnlyAsync();
        var (other, otherRefresh) = await SignUpOverHttpsAsync();
        using var start = await StartConfirmAsync(user.AccessToken, "Password");
        var url = await UrlOfAsync(start);
        const string failed = ApiFactory.AllowedOrigin + "/settings/password?googleError=failed";

        using (var noSession = await FinishConfirmAsync(start, url, Subject, refresh: null))
        {
            AssertFailed(noSession, failed);
            AssertRefusedFor("sessionMismatch", user.User.Id);
        }

        using (var otherSession = await FinishConfirmAsync(start, url, Subject, otherRefresh))
        {
            AssertFailed(otherSession, failed);
        }

        Assert.Null((await SessionAsync(SessionOf(user.AccessToken))).EndedAt);
        Assert.Null((await SessionAsync(SessionOf(other.AccessToken))).EndedAt);
        using var signOut = await SendWithTokenAsync(HttpMethod.Post, "/api/v1/auth/sign-out", user.AccessToken);
        using var ended = await FinishConfirmAsync(start, url, Subject, refresh);
        AssertFailed(ended, failed);
        Assert.False(await FromDatabaseAsync(database => database.Sessions.AnyAsync(s => s.GoogleConfirmedAt != null)));
    }

    [Fact]
    public async Task Signing_out_everywhere_catches_a_session_a_confirmation_is_starting()
    {
        await using var confirming = Services.CreateAsyncScope();
        var database = confirming.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(ActorId);
        await database.Sessions
            .Where(s => s.Id == ActorUser.SessionId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(s => s.EndedAt, StoredNow())
                .SetProperty(s => s.EndReason, SessionEndReason.Replaced));
        var started = database.Sessions.Add(Session.Start(ActorId, "Laneway.Api.Tests", StoredNow())).Entity;
        await database.SaveChangesAsync();

        var signingOut = PostAsync("/api/v1/auth/sign-out-everywhere", new { });
        await WaitForLockWaitAsync();
        await transaction.CommitAsync();
        using var signedOut = await signingOut;

        Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);
        Assert.Equal(SessionEndReason.SignedOutEverywhere, (await SessionAsync(started.Id)).EndReason);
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

    private async Task<(SignedUp User, string Refresh)> SignUpWithGoogleOnlyAsync()
    {
        var (user, refresh) = await SignUpOverHttpsAsync();
        await RemovePasswordAsync(user.User.Id);
        await LinkGoogleAsync(user.User.Id, Subject);
        return (user, refresh);
    }

    private Task<string> IssueAccessTokenAsync(SignedUp user) => FromServicesAsync(services => Task.FromResult(
        services.GetRequiredService<AccessTokens>().Issue(user.User.Id, SessionOf(user.AccessToken)).Value));

    private Task<HttpResponseMessage> StartConfirmAsync(string accessToken, string returnTo) =>
        SendWithTokenAsync(HttpMethod.Post, Confirm, accessToken, new { returnTo }, BrowserHeaders());

    private static async Task<Uri> UrlOfAsync(HttpResponseMessage start) =>
        (await start.ReadEnvelope<GoogleUrlDto>()).Data!.Url;

    private Task<HttpResponseMessage> FinishConfirmAsync(
        HttpResponseMessage start, Uri url, string subject, string? refresh) =>
        CallBackAsync(
            start,
            $"code={Google.IssueCode(url, subject)}&state={StateOf(url)}",
            refresh is null ? null : $"{AuthCookies.Refresh}={refresh}");

    private Task<bool> SpendAsync(Guid sessionId) =>
        FromDatabaseAsync(database => GoogleConfirmation.TrySpendAsync(database, sessionId, StoredNow()));

    private Task MarkAsync(Guid sessionId) =>
        FromDatabaseAsync(database => database.Sessions
            .Where(s => s.Id == sessionId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.GoogleConfirmedAt, StoredNow())));
}
