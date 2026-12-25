using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class SessionTests : ApiTests
{
    public SessionTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Sign_out_ends_the_session_and_clears_the_cookie()
    {
        var (signedUp, cookie) = await SignUpOverHttpsAsync();
        var sid = SessionOf(signedUp.AccessToken);

        using var response = await SendOverHttpsAsync(HttpMethod.Post, "/api/v1/auth/sign-out", signedUp.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AuthCookieAssert.Cleared(response);
        var session = await SessionAsync(sid);
        Assert.Equal(SessionEndReason.SignedOut, session.EndReason);
        Assert.Equal(Time.GetUtcNow().UtcDateTime, session.EndedAt!.Value, TimeSpan.FromMilliseconds(1));
        await AssertSessionDeadAsync(signedUp.AccessToken, cookie);
        AssertEnded(sid, "SignedOut");
    }

    [Fact]
    public async Task Sign_out_leaves_the_users_other_sessions()
    {
        var (signedUp, _) = await SignUpOverHttpsAsync();
        var (other, otherCookie) = await SignInOverHttpsAsync(signedUp.User.Email);

        using var response = await SendOverHttpsAsync(HttpMethod.Post, "/api/v1/auth/sign-out", signedUp.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertSessionLiveAsync(other.AccessToken, otherCookie);
    }

    [Fact]
    public async Task Signing_out_of_an_ended_session_still_succeeds_and_keeps_its_reason()
    {
        var (signedUp, _) = await SignUpOverHttpsAsync();
        var sid = SessionOf(signedUp.AccessToken);
        await EndInDatabaseAsync(sid, SessionEndReason.TokenReused);

        var reply = await FromServicesAsync(services =>
            services.GetRequiredService<IAuthService>().SignOutAsync(signedUp.User.Id, sid));

        Assert.Equal((int)HttpStatusCode.NoContent, reply.Response.StatusCode);
        Assert.Same(AuthCookiesChange.Cleared, reply.Cookies);
        Assert.Equal(SessionEndReason.TokenReused, (await SessionAsync(sid)).EndReason);
        Assert.DoesNotContain(Logs(), log => log.Id.Name == "SessionEnded");
    }

    [Fact]
    public async Task Sign_out_everywhere_ends_every_session_of_the_user_and_no_one_elses()
    {
        var (signedUp, cookie) = await SignUpOverHttpsAsync();
        var (other, otherCookie) = await SignInOverHttpsAsync(signedUp.User.Email);

        using var response = await SendOverHttpsAsync(
            HttpMethod.Post, "/api/v1/auth/sign-out-everywhere", signedUp.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AuthCookieAssert.Cleared(response);
        foreach (var sid in new[] { SessionOf(signedUp.AccessToken), SessionOf(other.AccessToken) })
        {
            var session = await SessionAsync(sid);
            Assert.Equal(SessionEndReason.SignedOutEverywhere, session.EndReason);
            Assert.Equal(Time.GetUtcNow().UtcDateTime, session.EndedAt!.Value, TimeSpan.FromMilliseconds(1));
            AssertEnded(sid, "SignedOutEverywhere");
        }

        await AssertSessionDeadAsync(signedUp.AccessToken, cookie);
        await AssertSessionDeadAsync(other.AccessToken, otherCookie);
        using var bystander = await GetAsync($"/api/v1/users/{ActorId}");
        Assert.Equal(HttpStatusCode.OK, bystander.StatusCode);
    }

    [Fact]
    public async Task Sign_out_everywhere_keeps_the_reason_of_a_session_that_already_ended()
    {
        var (signedUp, _) = await SignUpOverHttpsAsync();
        var (other, _) = await SignInOverHttpsAsync(signedUp.User.Email);
        await EndInDatabaseAsync(SessionOf(other.AccessToken), SessionEndReason.TokenReused);

        using var response = await SendOverHttpsAsync(
            HttpMethod.Post, "/api/v1/auth/sign-out-everywhere", signedUp.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(SessionEndReason.TokenReused, (await SessionAsync(SessionOf(other.AccessToken))).EndReason);
        Assert.Single(Logs(), log => log.Id.Name == "SessionEnded");
    }

    [Fact]
    public async Task Sign_out_everywhere_waits_on_a_session_ending_and_keeps_its_reason()
    {
        var (signedUp, _) = await SignUpOverHttpsAsync();
        var (other, _) = await SignInOverHttpsAsync(signedUp.User.Email);
        var otherSid = SessionOf(other.AccessToken);
        await using var ending = Services.CreateAsyncScope();
        var database = ending.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.Sessions
            .Where(s => s.Id == otherSid)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.EndedAt, Time.GetUtcNow().UtcDateTime)
                .SetProperty(x => x.EndReason, SessionEndReason.SignedOut));

        var everywhere = SendOverHttpsAsync(
            HttpMethod.Post, "/api/v1/auth/sign-out-everywhere", signedUp.AccessToken);
        await WaitForLockWaitAsync();
        await transaction.CommitAsync();
        using var response = await everywhere;

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(SessionEndReason.SignedOut, (await SessionAsync(otherSid)).EndReason);
        Assert.Equal(
            SessionEndReason.SignedOutEverywhere, (await SessionAsync(SessionOf(signedUp.AccessToken))).EndReason);
        Assert.Single(Logs(), log => log.Id.Name == "SessionEnded");
    }

    [Fact]
    public async Task The_session_list_shows_active_sessions_newest_use_first()
    {
        var (signedUp, firstCookie) = await SignUpOverHttpsAsync();
        Time.Advance(TimeSpan.FromMinutes(5));
        var (second, _) = await SignInOverHttpsAsync(signedUp.User.Email, "Mozilla/5.0 (Macintosh) Firefox/131.0");
        Time.Advance(TimeSpan.FromMinutes(5));
        (await RefreshAsync(firstCookie)).Dispose();
        var (ended, _) = await SignInOverHttpsAsync(signedUp.User.Email);
        await EndInDatabaseAsync(SessionOf(ended.AccessToken), SessionEndReason.SignedOut);
        var (idle, _) = await SignInOverHttpsAsync(signedUp.User.Email);
        await FromDatabaseAsync(database => database.Sessions
            .Where(s => s.Id == SessionOf(idle.AccessToken))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastUsedAt, x => x.LastUsedAt - Session.IdleTimeout)));

        using var response = await SendOverHttpsAsync(HttpMethod.Get, "/api/v1/auth/sessions", second.AccessToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var sessions = (await response.ReadEnvelope<List<SessionDto>>()).Data!;
        Assert.Equal([SessionOf(signedUp.AccessToken), SessionOf(second.AccessToken)], sessions.Select(s => s.Id));
        Assert.Equal([false, true], sessions.Select(s => s.Current));
        var stored = await SessionAsync(SessionOf(second.AccessToken));
        var listed = sessions[1];
        Assert.Equal(stored.CreatedAt, listed.CreatedAt, TimeSpan.FromMilliseconds(1));
        Assert.Equal(stored.LastUsedAt, listed.LastUsedAt, TimeSpan.FromMilliseconds(1));
        Assert.Equal(stored.ExpiresAt, listed.ExpiresAt, TimeSpan.FromMilliseconds(1));
        Assert.Equal("Mozilla/5.0 (Macintosh) Firefox/131.0", listed.UserAgent);
        Assert.True(sessions[0].LastUsedAt > listed.LastUsedAt);
    }

    [Fact]
    public async Task The_session_list_shows_only_the_callers_sessions()
    {
        var (signedUp, _) = await SignUpOverHttpsAsync();

        using var response = await SendOverHttpsAsync(HttpMethod.Get, "/api/v1/auth/sessions", signedUp.AccessToken);

        var listed = Assert.Single((await response.ReadEnvelope<List<SessionDto>>()).Data!);
        Assert.Equal(SessionOf(signedUp.AccessToken), listed.Id);
    }

    [Fact]
    public async Task Ending_another_session_from_the_list_leaves_the_callers()
    {
        var (signedUp, cookie) = await SignUpOverHttpsAsync();
        var (other, otherCookie) = await SignInOverHttpsAsync(signedUp.User.Email);
        var sid = SessionOf(other.AccessToken);

        using var response = await SendOverHttpsAsync(
            HttpMethod.Post, $"/api/v1/auth/sessions/{sid}/sign-out", signedUp.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AuthCookieAssert.Untouched(response);
        var session = await SessionAsync(sid);
        Assert.Equal(SessionEndReason.EndedFromSessionList, session.EndReason);
        Assert.Equal(Time.GetUtcNow().UtcDateTime, session.EndedAt!.Value, TimeSpan.FromMilliseconds(1));
        await AssertSessionDeadAsync(other.AccessToken, otherCookie);
        await AssertSessionLiveAsync(signedUp.AccessToken, cookie);
        AssertEnded(sid, "EndedFromSessionList");
    }

    [Fact]
    public async Task Ending_the_callers_own_session_from_the_list_clears_the_cookie()
    {
        var (signedUp, cookie) = await SignUpOverHttpsAsync();
        var sid = SessionOf(signedUp.AccessToken);

        using var response = await SendOverHttpsAsync(
            HttpMethod.Post, $"/api/v1/auth/sessions/{sid}/sign-out", signedUp.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AuthCookieAssert.Cleared(response);
        Assert.Equal(SessionEndReason.EndedFromSessionList, (await SessionAsync(sid)).EndReason);
        await AssertSessionDeadAsync(signedUp.AccessToken, cookie);
    }

    [Fact]
    public async Task Ending_an_already_ended_session_from_the_list_gets_204_and_keeps_its_reason()
    {
        var (signedUp, _) = await SignUpOverHttpsAsync();
        var (other, _) = await SignInOverHttpsAsync(signedUp.User.Email);
        var sid = SessionOf(other.AccessToken);
        await EndInDatabaseAsync(sid, SessionEndReason.SignedOut);

        using var response = await SendOverHttpsAsync(
            HttpMethod.Post, $"/api/v1/auth/sessions/{sid}/sign-out", signedUp.AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AuthCookieAssert.Untouched(response);
        Assert.Equal(SessionEndReason.SignedOut, (await SessionAsync(sid)).EndReason);
        Assert.DoesNotContain(Logs(), log => log.Id.Name == "SessionEnded");
    }

    [Fact]
    public async Task Someone_elses_session_gets_404_and_lives_on()
    {
        var (signedUp, _) = await SignUpOverHttpsAsync();

        using var response = await SendOverHttpsAsync(
            HttpMethod.Post, $"/api/v1/auth/sessions/{ActorUser.SessionId}/sign-out", signedUp.AccessToken);

        await AssertSessionNotFoundAsync(response, ActorUser.SessionId);
        Assert.Null((await SessionAsync(ActorUser.SessionId)).EndedAt);
        using var bystander = await GetAsync($"/api/v1/users/{ActorId}");
        Assert.Equal(HttpStatusCode.OK, bystander.StatusCode);
    }

    [Fact]
    public async Task A_missing_session_gets_404()
    {
        var missing = Guid.NewGuid();

        using var response = await SendOverHttpsAsync(
            HttpMethod.Post, $"/api/v1/auth/sessions/{missing}/sign-out", ActorUser.AccessToken);

        await AssertSessionNotFoundAsync(response, missing);
    }

    [Fact]
    public async Task A_sign_in_replaces_the_browsers_session_even_when_it_is_another_users()
    {
        var (signedUp, cookie) = await SignUpOverHttpsAsync();
        var (other, otherCookie) = await SignInOverHttpsAsync(signedUp.User.Email);
        using var rotated = await RefreshAsync(cookie);
        var newestCookie = AuthCookieAssert.Refresh(rotated, Session.AbsoluteLifetime);
        Time.Advance(AccessTokens.Lifetime + TimeSpan.FromMinutes(5));

        using var response = await PostFromSignedInBrowserAsync(
            "/api/v1/auth/sign-in",
            new { email = ActorUser.User.Email, password = TestUser.Password },
            signedUp.AccessToken,
            cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var started = SessionOf((await ReadSignedInAsync(response)).AccessToken);
        Assert.Equal(ActorId, (await SessionAsync(started)).UserId);
        var sid = SessionOf(signedUp.AccessToken);
        await AssertReplacedAsync(sid);
        using var refresh = await RefreshAsync(newestCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        Assert.Null((await SessionAsync(SessionOf(other.AccessToken))).EndedAt);
        using var otherRefresh = await RefreshAsync(otherCookie);
        Assert.Equal(HttpStatusCode.OK, otherRefresh.StatusCode);
    }

    [Fact]
    public async Task A_failed_sign_in_leaves_the_browsers_session()
    {
        var (signedUp, cookie) = await SignUpOverHttpsAsync();

        using var response = await PostFromSignedInBrowserAsync(
            "/api/v1/auth/sign-in",
            new { email = ActorUser.User.Email, password = "wrong plum tractor" },
            signedUp.AccessToken,
            cookie);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AuthCookieAssert.Untouched(response);
        await AssertSessionLiveAsync(signedUp.AccessToken, cookie);
    }

    [Fact]
    public async Task A_verification_link_replaces_the_browsers_session_and_a_dead_one_leaves_it()
    {
        var (signedUp, cookie) = await SignUpOverHttpsAsync();
        var body = new { token = await VerifyTokenForNewUserAsync() };

        using var used = await PostFromSignedInBrowserAsync(
            "/api/v1/auth/verify-email", body, signedUp.AccessToken, cookie);

        Assert.Equal(HttpStatusCode.OK, used.StatusCode);
        await AssertReplacedAsync(SessionOf(signedUp.AccessToken));
        var started = (await ReadSignedInAsync(used)).AccessToken;
        var startedCookie = AuthCookieAssert.Refresh(used, Session.AbsoluteLifetime);

        using var dead = await PostFromSignedInBrowserAsync(
            "/api/v1/auth/verify-email", body, started, startedCookie);

        Assert.Equal(HttpStatusCode.BadRequest, dead.StatusCode);
        await AssertSessionLiveAsync(started, startedCookie);
    }

    [Theory]
    [InlineData("sign-in")]
    [InlineData("verify-email")]
    public async Task A_browser_of_a_user_pending_deletion_can_start_a_session_as_someone_else(string route)
    {
        var (leaver, cookie) = await SignUpOverHttpsAsync();
        object body = route == "sign-in"
            ? new { email = ActorUser.User.Email, password = TestUser.Password }
            : new { token = await VerifyTokenForNewUserAsync() };
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == leaver.User.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, StoredNow() + TimeSpan.FromDays(14))));

        using var response = await PostFromSignedInBrowserAsync(
            $"/api/v1/auth/{route}", body, leaver.AccessToken, cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertReplacedAsync(SessionOf(leaver.AccessToken));
    }

    private async Task<string> VerifyTokenForNewUserAsync()
    {
        var email = NewEmail();
        using var signUp = await PostOverHttpsAsync("/api/v1/auth/sign-up", SignUpBody(email));
        Assert.Equal(HttpStatusCode.Accepted, signUp.StatusCode);
        return await VerifyTokenSentToAsync(email);
    }

    private Task<HttpResponseMessage> PostFromSignedInBrowserAsync(
        string path, object body, string accessToken, string refreshToken) =>
        PostOverHttpsAsync(
            path, body, cookies: $"{AuthCookies.Access}={accessToken}; {AuthCookies.Refresh}={refreshToken}");

    private async Task AssertReplacedAsync(Guid sid)
    {
        var session = await SessionAsync(sid);
        Assert.Equal(SessionEndReason.Replaced, session.EndReason);
        Assert.Equal(Time.GetUtcNow().UtcDateTime, session.EndedAt!.Value, TimeSpan.FromMilliseconds(1));
        AssertEnded(sid, "Replaced");
    }

    private async Task<(SignedIn SignedIn, string Cookie)> SignInOverHttpsAsync(
        string email, string userAgent = "Laneway.Api.Tests")
    {
        using var response = await PostOverHttpsAsync(
            "/api/v1/auth/sign-in", new { email, password = SignUpPassword }, userAgent);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadSignedInAsync(response),
            AuthCookieAssert.Refresh(response, Session.AbsoluteLifetime));
    }

    private Task<Session> SessionAsync(Guid sid) =>
        FromDatabaseAsync(database => database.Sessions.AsNoTracking().SingleAsync(s => s.Id == sid));

    private Task EndInDatabaseAsync(Guid sid, SessionEndReason reason) =>
        FromDatabaseAsync(database => database.Sessions
            .Where(s => s.Id == sid)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.EndedAt, Time.GetUtcNow().UtcDateTime)
                .SetProperty(x => x.EndReason, reason)));

    private void AssertEnded(Guid sid, string endReason)
    {
        var logged = Assert.Single(
            Logs(), log => log.Id.Name == "SessionEnded" && log.GetStructuredStateValue("sid") == sid.ToString());
        Assert.Equal(AuthLog.Category, logged.Category);
        Assert.Equal(endReason, logged.GetStructuredStateValue("endReason"));
    }

    private async Task AssertSessionDeadAsync(string accessToken, string cookie)
    {
        using var read = await SendOverHttpsAsync(HttpMethod.Get, "/api/v1/auth/sessions", accessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, read.StatusCode);
        using var refresh = await RefreshAsync(cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    private async Task AssertSessionLiveAsync(string accessToken, string cookie)
    {
        using var read = await SendOverHttpsAsync(HttpMethod.Get, "/api/v1/auth/sessions", accessToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var refresh = await RefreshAsync(cookie);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
    }

    private static async Task AssertSessionNotFoundAsync(HttpResponseMessage response, Guid sid)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        AuthCookieAssert.Untouched(response);
        var error = Assert.Single((await response.ReadEnvelope<object>()).Errors!);
        Assert.Equal(ErrorCodes.NotFound, error.Code);
        Assert.Equal($"Session {sid} does not exist.", error.Message);
    }
}
