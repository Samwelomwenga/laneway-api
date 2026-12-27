using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleLinkTests : GoogleFlowTests
{
    private const string Pane = ApiFactory.AllowedOrigin + "/settings/password";

    public GoogleLinkTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Linking_takes_any_google_email_ends_no_session_and_emails_the_masked_address()
    {
        var (user, refresh) = await SignUpOverHttpsAsync();
        var other = SessionOf(await StartSessionAsync(user.User.Id));

        using var start = await StartLinkAsync(user.AccessToken);
        var url = await UrlOfAsync(start);
        Assert.Equal(600, MaxAge(FlowCookie(start)));
        using var finish = await FinishLinkAsync(start, url, refresh, new GoogleProfile("jane.doe@work.example", EmailVerified: false));

        Assert.Equal($"{Pane}?googleLinked=1", finish.Headers.Location!.AbsoluteUri);
        AssertFlowCleared(finish);
        Assert.Single(finish.Headers.GetValues("Set-Cookie"));
        var link = Assert.Single(await LinksAsync());
        Assert.Equal((user.User.Id, Subject, StoredNow()), (link.UserId, link.Subject, link.LinkedAt));
        Assert.Null((await SessionAsync(SessionOf(user.AccessToken))).EndedAt);
        Assert.Null((await SessionAsync(other)).EndedAt);
        var email = await Brevo.AwaitEmailAsync(user.User.Email, "GoogleLinked");
        Assert.Contains("The Google account is j•••@w•••.example.", email.Text, StringComparison.Ordinal);
        var logged = Assert.Single(LogsOf(AuthLog.Category, "GoogleLinked"));
        Assert.Equal(user.User.Id.ToString(), logged.GetStructuredStateValue("sub"));
        Assert.Equal(SessionOf(user.AccessToken).ToString(), logged.GetStructuredStateValue("sid"));
        AssertNothingFromGoogleLogged();

        using var again = await StartLinkAsync(user.AccessToken);
        await AssertConflictAsync(again, ErrorCodes.HasGoogleLink);
        Assert.False(again.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task A_link_starts_only_past_the_csrf_check_and_with_google_up()
    {
        using (var forged = await SendWithTokenAsync(
            HttpMethod.Post, "/api/v1/auth/google/link", ActorUser.AccessToken, new { password = TestUser.Password }))
        {
            Assert.Equal(ErrorCodes.CsrfRejected, Assert.Single(await forged.ReadErrors()).Code);
        }

        Google.Unreachable = true;
        using var offline = await StartLinkAsync(ActorUser.AccessToken, TestUser.Password);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, offline.StatusCode);
        Assert.Equal(ErrorCodes.GoogleUnavailable, Assert.Single(await offline.ReadErrors()).Code);
        AssertRefusedFor("googleUnavailable", ActorId);
    }

    [Fact]
    public async Task Only_the_live_session_that_asked_can_finish_a_link()
    {
        var (user, refresh) = await SignUpOverHttpsAsync();
        var (_, otherRefresh) = await SignUpOverHttpsAsync();
        using var start = await StartLinkAsync(user.AccessToken);
        var url = await UrlOfAsync(start);

        using (var cancelled = await CallBackAsync(start, $"error=access_denied&state={StateOf(url)}"))
        {
            AssertFailed(cancelled, $"{Pane}?googleError=cancelled");
        }

        using (var noSession = await FinishLinkAsync(start, url, refresh: null))
        {
            AssertFailed(noSession, $"{Pane}?googleError=failed");
        }

        using (var otherUser = await FinishLinkAsync(start, url, otherRefresh))
        {
            AssertFailed(otherUser, $"{Pane}?googleError=failed");
        }

        using var signOut = await SendWithTokenAsync(HttpMethod.Post, "/api/v1/auth/sign-out", user.AccessToken);
        using var ended = await FinishLinkAsync(start, url, refresh);

        AssertFailed(ended, $"{Pane}?googleError=failed");
        Assert.Empty(await LinksAsync());
        Assert.Equal(
            ["cancelled", "sessionMismatch", "sessionMismatch", "sessionMismatch"],
            LogsOf(AuthLog.Category, "GoogleFlowFailed").Select(log => log.GetStructuredStateValue("reason")));
    }

    [Fact]
    public async Task An_identity_someone_else_linked_meanwhile_is_linkedElsewhere()
    {
        var (user, refresh) = await SignUpOverHttpsAsync();
        using var start = await StartLinkAsync(user.AccessToken);
        var url = await UrlOfAsync(start);
        await using var linking = Services.CreateAsyncScope();
        var database = linking.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        database.ExternalLogins.Add(ExternalLogin.Google(ActorId, Subject, StoredNow()));
        await database.SaveChangesAsync();

        var finishing = FinishLinkAsync(start, url, refresh);
        await WaitForLockWaitAsync();
        await transaction.CommitAsync();
        using var finish = await finishing;

        AssertFailed(finish, $"{Pane}?googleError=linkedElsewhere");
        AssertRefusedFor("linkedElsewhere", user.User.Id);
        Assert.Equal(ActorId, Assert.Single(await LinksAsync()).UserId);
    }

    [Fact]
    public async Task A_user_linked_meanwhile_keeps_that_link()
    {
        var (user, refresh) = await SignUpOverHttpsAsync();
        using var start = await StartLinkAsync(user.AccessToken);
        var url = await UrlOfAsync(start);
        await LinkGoogleAsync(user.User.Id, "another-google-sub");

        using var finish = await FinishLinkAsync(start, url, refresh);

        AssertFailed(finish, $"{Pane}?googleError=failed");
        AssertRefusedFor("userLinked", user.User.Id);
        Assert.Equal("another-google-sub", Assert.Single(await LinksAsync()).Subject);
    }

    [Fact]
    public async Task Unlinking_removes_the_link_ends_every_other_session_and_emails_the_user()
    {
        await LinkGoogleAsync(ActorId, Subject);
        var other = SessionOf(await StartSessionAsync(ActorId));

        using var unlinked = await UnlinkAsync();

        Assert.Equal(HttpStatusCode.NoContent, unlinked.StatusCode);
        Assert.Empty(await LinksAsync());
        Assert.Equal(SessionEndReason.GoogleUnlinked, (await SessionAsync(other)).EndReason);
        Assert.Null((await SessionAsync(ActorUser.SessionId)).EndedAt);
        var email = await AwaitEmailAsync(ActorUser.User.Email);
        Assert.Equal("Google was unlinked from your Laneway account", email.Subject);
        var logged = Assert.Single(LogsOf(AuthLog.Category, "GoogleUnlinked"));
        Assert.Equal(ActorId.ToString(), logged.GetStructuredStateValue("sub"));
        Assert.Equal(ActorUser.SessionId.ToString(), logged.GetStructuredStateValue("sid"));
        AssertNothingFromGoogleLogged();

        var kept = SessionOf(await StartSessionAsync(ActorId));
        using var again = await UnlinkAsync();
        await AssertConflictAsync(again, ErrorCodes.NoGoogleLink);
        Assert.Null((await SessionAsync(kept)).EndedAt);
    }

    [Fact]
    public async Task Unlinking_needs_the_csrf_check_and_a_password_to_fall_back_on()
    {
        await LinkGoogleAsync(ActorId, Subject);
        using (var forged = await SendWithTokenAsync(
            HttpMethod.Post, "/api/v1/auth/google/unlink", ActorUser.AccessToken, new { password = TestUser.Password }))
        {
            Assert.Equal(ErrorCodes.CsrfRejected, Assert.Single(await forged.ReadErrors()).Code);
        }

        await RemovePasswordAsync(ActorId);
        using var onlyWayIn = await UnlinkAsync();

        await AssertConflictAsync(onlyWayIn, ErrorCodes.NoPassword);
        Assert.Single(await LinksAsync());
        Assert.Equal(0, await FromDatabaseAsync(database =>
            database.Users.Where(u => u.Id == ActorId).Select(u => u.FailedSignInCount).SingleAsync()));
    }

    private Task<HttpResponseMessage> UnlinkAsync() => SendWithTokenAsync(
        HttpMethod.Post,
        "/api/v1/auth/google/unlink",
        ActorUser.AccessToken,
        new { password = TestUser.Password },
        BrowserHeaders());

    private Task<HttpResponseMessage> StartLinkAsync(string accessToken, string password = SignUpPassword) =>
        SendWithTokenAsync(HttpMethod.Post, "/api/v1/auth/google/link", accessToken, new { password }, BrowserHeaders());

    private Task<HttpResponseMessage> FinishLinkAsync(
        HttpResponseMessage start, Uri url, string? refresh, GoogleProfile? profile = null) =>
        CallBackAsync(
            start,
            $"code={Google.IssueCode(url, Subject, profile)}&state={StateOf(url)}",
            refresh is null ? null : $"{AuthCookies.Refresh}={refresh}");

    private static async Task AssertConflictAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = Assert.Single(await response.ReadErrors());
        Assert.Equal((null, code), (error.Field, error.Code));
    }
}
