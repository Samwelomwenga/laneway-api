using System.Diagnostics.Metrics;
using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleSignInTests : ApiTests
{
    private const string Subject = "108204268033311374519";

    private const string Failed = ApiFactory.AllowedOrigin + "/sign-in?googleError=failed";

    public GoogleSignInTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task A_linked_user_signs_in_and_the_browsers_old_session_ends()
    {
        await LinkGoogleAsync(ActorId, Subject);
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == ActorId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.SignInBlockedUntil, StoredNow() + TimeSpan.FromMinutes(5))));
        var (other, otherRefresh) = await SignUpOverHttpsAsync();

        using var start = await GetAsBrowserAsync("start?returnTo=%2Fboards%2F1%3Fcard%3D2");
        var flow = FlowCookie(start);
        Assert.Equal(600, MaxAge(flow));
        using var finish = await FinishAsync(start, Subject, $"{AuthCookies.Refresh}={otherRefresh}");

        Assert.Equal(HttpStatusCode.Redirect, finish.StatusCode);
        Assert.Equal($"{ApiFactory.AllowedOrigin}/boards/1?card=2", finish.Headers.Location!.AbsoluteUri);
        AssertFlowCleared(finish);
        var access = SetCookie(finish, AuthCookies.Access).Split(';')[0].Split('=', 2)[1];
        Assert.StartsWith("lnw_rt_", SetCookie(finish, AuthCookies.Refresh).Split('=', 2)[1], StringComparison.Ordinal);
        using var profile = await SendWithTokenAsync(HttpMethod.Get, "/api/v1/profile", access);
        Assert.Equal(ActorId, (await profile.ReadEnvelope<UserDto>()).Data!.Id);
        var replaced = await SessionAsync(SessionOf(other.AccessToken));
        Assert.Equal(SessionEndReason.Replaced, replaced.EndReason);
        Assert.Null((await SessionAsync(ActorUser.SessionId)).EndedAt);
        Assert.Contains(
            Logs(),
            log => log.Id.Name == "SignInSucceeded" && log.GetStructuredStateValue("sid") == SessionOf(access).ToString());
        AssertNothingFromGoogleLogged();
    }

    [Fact]
    public async Task A_user_pending_deletion_goes_through_google_and_gets_the_limited_session()
    {
        await LinkGoogleAsync(ActorId, Subject);
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == ActorId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, StoredNow() + TimeSpan.FromDays(14))));
        var signedIn = $"{AuthCookies.Access}={ActorUser.AccessToken}";

        using var start = await GetAsBrowserAsync("start", signedIn);
        using var finish = await FinishAsync(start, Subject, signedIn);

        Assert.Equal($"{ApiFactory.AllowedOrigin}/", finish.Headers.Location!.AbsoluteUri);
        var access = SetCookie(finish, AuthCookies.Access).Split(';')[0].Split('=', 2)[1];
        using var workspaces = await SendWithTokenAsync(HttpMethod.Get, "/api/v1/workspaces", access);
        Assert.Equal(ErrorCodes.PendingDeletion, Assert.Single(await workspaces.ReadErrors()).Code);
        using var cancel = await SendWithTokenAsync(HttpMethod.Post, "/api/v1/auth/cancel-deletion", access);
        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
    }

    [Fact]
    public async Task An_unverified_user_gets_no_session_and_the_browser_keeps_its_own()
    {
        var unverified = await CreateUserAsync();
        await LinkGoogleAsync(unverified.Id, Subject);
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == unverified.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.Verified, false)));
        var (other, otherRefresh) = await SignUpOverHttpsAsync();
        var sessions = await FromDatabaseAsync(database => database.Sessions.CountAsync());

        using var start = await GetAsBrowserAsync("start");
        using var finish = await FinishAsync(start, Subject, $"{AuthCookies.Refresh}={otherRefresh}");

        AssertFailed(finish, $"{ApiFactory.AllowedOrigin}/sign-in?googleError=emailNotVerified");
        Assert.Equal(sessions, await FromDatabaseAsync(database => database.Sessions.CountAsync()));
        Assert.Null((await SessionAsync(SessionOf(other.AccessToken))).EndedAt);
        var logged = Assert.Single(LogsOf(AuthLog.Category, "GoogleFlowFailed"));
        Assert.Equal("emailNotVerified", logged.GetStructuredStateValue("reason"));
        Assert.Equal(unverified.Id.ToString(), logged.GetStructuredStateValue("sub"));
        AssertNothingFromGoogleLogged();
    }

    [Fact]
    public async Task A_trusted_email_links_its_verified_user_signs_them_in_and_emails_them()
    {
        var user = await CreateUserAsync();
        var photo = new Uri("https://photos.example/ana.png");
        var workspace = await CreateWorkspaceAsync("Weavers");
        await FromDatabaseAsync(async database =>
        {
            database.Invites.Add(new Invite
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspace.Id,
                Email = user.User.Email,
                Role = "Normal",
                InvitedBy = ActorId,
                CreatedAt = StoredNow(),
                ExpiresAt = StoredNow() + Invites.Lifetime,
                EmailedAt = StoredNow()
            });
            await database.SaveChangesAsync();
            return await database.Users
                .Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.ProfilePictureUrl, photo));
        });

        using var finish = await SignInWithGoogleAsync(TrustedProfileOf(user));

        Assert.Equal($"{ApiFactory.AllowedOrigin}/", finish.Headers.Location!.AbsoluteUri);
        AssertFlowCleared(finish);
        var access = SetCookie(finish, AuthCookies.Access).Split(';')[0].Split('=', 2)[1];
        using var profile = await SendWithTokenAsync(HttpMethod.Get, "/api/v1/profile", access);
        Assert.Equal(user.Id, (await profile.ReadEnvelope<UserDto>()).Data!.Id);
        var link = Assert.Single(await LinksAsync());
        Assert.Equal((user.Id, Subject, StoredNow()), (link.UserId, link.Subject, link.LinkedAt));
        var email = await AwaitEmailAsync(user.User.Email);
        Assert.Equal("Google was linked to your Laneway account", email.Subject);
        Assert.Equal(user.Id.ToString(), Assert.Single(LogsOf(AuthLog.Category, "GoogleLinked")).GetStructuredStateValue("sub"));
        AssertNothingFromGoogleLogged();
        Assert.True(await FromDatabaseAsync(database => database.Invites.AnyAsync(i => i.Email == user.User.Email)));
        Assert.False(await FromDatabaseAsync(database => database.WorkspaceMembers.AnyAsync(m => m.UserId == user.Id)));
        Assert.Equal(photo, await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == user.Id).Select(u => u.ProfilePictureUrl).SingleAsync()));
    }

    [Fact]
    public async Task An_untrusted_email_a_verified_user_holds_is_refused_and_changes_nothing()
    {
        var sessions = await FromDatabaseAsync(database => database.Sessions.CountAsync());

        using var finish = await SignInWithGoogleAsync(new GoogleProfile(ActorUser.User.Email));

        AssertFailed(finish, $"{ApiFactory.AllowedOrigin}/sign-in?googleError=emailInUse");
        AssertRefusedFor("emailInUse", ActorId);
        Assert.Empty(await LinksAsync());
        Assert.Equal(sessions, await FromDatabaseAsync(database => database.Sessions.CountAsync()));
        Assert.False(await FromDatabaseAsync(database => database.Deliveries.AnyAsync()));
    }

    [Fact]
    public async Task A_linked_identity_signs_in_its_own_user_when_its_email_matches_someone_else()
    {
        var other = await CreateUserAsync();
        await LinkGoogleAsync(ActorId, Subject);

        using var finish = await SignInWithGoogleAsync(TrustedProfileOf(other));

        var access = SetCookie(finish, AuthCookies.Access).Split(';')[0].Split('=', 2)[1];
        using var profile = await SendWithTokenAsync(HttpMethod.Get, "/api/v1/profile", access);
        var signedIn = (await profile.ReadEnvelope<UserDto>()).Data!;
        Assert.Equal((ActorId, ActorUser.User.Email), (signedIn.Id, signedIn.Email));
        Assert.Equal(ActorId, Assert.Single(await LinksAsync()).UserId);
    }

    [Fact]
    public async Task A_user_linked_to_another_identity_keeps_that_link()
    {
        await LinkGoogleAsync(ActorId, "another-google-sub");

        using var finish = await SignInWithGoogleAsync(TrustedProfileOf(ActorUser));

        AssertFailed(finish, Failed);
        AssertRefusedFor("userLinked", ActorId);
        Assert.Equal("another-google-sub", Assert.Single(await LinksAsync()).Subject);
        Assert.False(await FromDatabaseAsync(database => database.Deliveries.AnyAsync()));
    }

    [Fact]
    public async Task An_identity_linked_to_someone_else_meanwhile_ends_on_failed()
    {
        var winner = await CreateUserAsync();
        await using var linking = Services.CreateAsyncScope();
        var database = linking.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        database.ExternalLogins.Add(ExternalLogin.Google(winner.Id, Subject, StoredNow()));
        await database.SaveChangesAsync();

        var finishing = SignInWithGoogleAsync(TrustedProfileOf(ActorUser));
        await WaitForLockWaitAsync();
        await transaction.CommitAsync();
        using var finish = await finishing;

        AssertFailed(finish, Failed);
        AssertRefusedFor("identityLinked", ActorId);
        Assert.Equal(winner.Id, Assert.Single(await LinksAsync()).UserId);
    }

    [Fact]
    public async Task A_user_purged_meanwhile_gets_no_link()
    {
        await using var purging = Services.CreateAsyncScope();
        var database = purging.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.Users
            .Where(u => u.Id == ActorId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(u => u.Email, string.Empty)
                .SetProperty(u => u.DeletedAt, StoredNow())
                .SetProperty(u => u.PurgedAt, StoredNow()));

        var finishing = SignInWithGoogleAsync(TrustedProfileOf(ActorUser));
        await WaitForLockWaitAsync();
        await transaction.CommitAsync();
        using var finish = await finishing;

        AssertFailed(finish, Failed);
        AssertRefusedFor("unlinked", userId: null);
        Assert.Empty(await LinksAsync());
    }

    [Fact]
    public async Task Every_failed_flow_redirects_clears_its_cookie_and_logs_and_counts_its_reason()
    {
        using var failures = new MetricCollector<long>(
            Services.GetRequiredService<IMeterFactory>(), AuthMeter.Name, AuthMeter.GoogleFailuresName);

        Google.Unreachable = true;
        using (var offline = await GetAsBrowserAsync("start"))
        {
            Assert.Equal(Failed, offline.Headers.Location!.AbsoluteUri);
            Assert.False(offline.Headers.Contains("Set-Cookie"));
        }

        Google.Unreachable = false;
        using (var unlinkedStart = await GetAsBrowserAsync("start"))
        using (var unlinked = await FinishAsync(unlinkedStart, Subject))
        {
            AssertFailed(unlinked, Failed);
        }

        using (var start = await GetAsBrowserAsync("start"))
        {
            var state = StateOf(start);
            using var cancelled = await CallBackAsync(start, $"error=access_denied&state={state}");
            AssertFailed(cancelled, $"{ApiFactory.AllowedOrigin}/sign-in?googleError=cancelled");
            using var broken = await CallBackAsync(start, $"error=server_error&state={state}");
            AssertFailed(broken, Failed);
            using var badCode = await CallBackAsync(start, $"code=made-up&state={state}");
            AssertFailed(badCode, Failed);
            using var forged = await CallBackAsync(start, "code=made-up&state=forged");
            AssertFailed(forged, Failed);
            using var noCookie = await GetAsBrowserAsync($"callback?code=made-up&state={state}");
            AssertFailed(noCookie, Failed);
        }

        var logged = LogsOf(AuthLog.Category, "GoogleFlowFailed");
        Assert.Equal(
            ["googleUnavailable", "unlinked", "cancelled", "googleError", "codeRefused", "stateMismatch", "missingFlow"],
            logged.Select(log => log.GetStructuredStateValue("reason")));
        Assert.All(logged, log => Assert.Equal(
            log.GetStructuredStateValue("reason") == "cancelled" ? LogLevel.Information : LogLevel.Warning, log.Level));
        Assert.Equal(
            ["google_unavailable", "unlinked", "cancelled", "google_error", "code_refused", "state_mismatch", "missing_flow"],
            failures.GetMeasurementSnapshot().Select(measurement => measurement.Tags["reason"]));
        AssertNothingFromGoogleLogged();
    }

    [Fact]
    public async Task Start_and_callback_share_a_limit_of_20_a_minute_and_a_refusal_redirects()
    {
        using var start = await GetAsBrowserAsync("start");
        for (var request = 0; request < 19; request++)
        {
            using var _ = await GetAsBrowserAsync(request % 2 == 0 ? "callback" : "start");
        }

        using var limitedStart = await GetAsBrowserAsync("start");
        using var limitedCallback = await FinishAsync(start, Subject);

        const string tooMany = ApiFactory.AllowedOrigin + "/sign-in?googleError=tooManyRequests";
        Assert.Equal(HttpStatusCode.Redirect, limitedStart.StatusCode);
        Assert.Equal(tooMany, limitedStart.Headers.Location!.AbsoluteUri);
        AssertFailed(limitedCallback, tooMany);
        Assert.Equal(
            ["google-flow", "google-flow"],
            LogsOf(AuthLog.Category, "RateLimited").Select(log => log.GetStructuredStateValue("policy")));
    }

    private async Task<HttpResponseMessage> GetAsBrowserAsync(string route, string? cookies = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/auth/google/{route}");
        if (cookies is not null)
        {
            request.Headers.Add("Cookie", cookies);
        }

        return await Https.SendAsync(request);
    }

    private Task<HttpResponseMessage> FinishAsync(
        HttpResponseMessage start, string subject, string? cookies = null, GoogleProfile? profile = null) =>
        CallBackAsync(
            start, $"code={Google.IssueCode(start.Headers.Location!, subject, profile)}&state={StateOf(start)}", cookies);

    private async Task<HttpResponseMessage> SignInWithGoogleAsync(GoogleProfile profile)
    {
        using var start = await GetAsBrowserAsync("start");
        return await FinishAsync(start, Subject, profile: profile);
    }

    private static GoogleProfile TrustedProfileOf(TestUser user) => new(user.User.Email, HostedDomain: "example.com");

    private Task<List<ExternalLogin>> LinksAsync() =>
        FromDatabaseAsync(database => database.ExternalLogins.AsNoTracking().ToListAsync());

    private void AssertRefusedFor(string reason, Guid? userId)
    {
        var logged = Assert.Single(LogsOf(AuthLog.Category, "GoogleFlowFailed"));
        Assert.Equal(reason, logged.GetStructuredStateValue("reason"));
        Assert.Equal(userId?.ToString(), logged.GetStructuredStateValue("sub"));
        AssertNothingFromGoogleLogged();
    }

    private Task<HttpResponseMessage> CallBackAsync(HttpResponseMessage start, string query, string? cookies = null)
    {
        var flow = FlowCookie(start).Split(';')[0];
        return GetAsBrowserAsync($"callback?{query}", cookies is null ? flow : $"{flow}; {cookies}");
    }

    private static string StateOf(HttpResponseMessage start) =>
        QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();

    private static string FlowCookie(HttpResponseMessage response) => SetCookie(response, AuthCookies.GoogleFlowCookie);

    private static string SetCookie(HttpResponseMessage response, string name)
    {
        var cookie = Assert.Single(
            response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith(name + "=", StringComparison.Ordinal));
        var attributes = cookie.Split("; ").Skip(1).Where(part => !part.StartsWith("max-age", StringComparison.Ordinal));
        Assert.Equal(["httponly", "path=/", "samesite=lax", "secure"], attributes.Order(StringComparer.Ordinal));
        return cookie;
    }

    private static int MaxAge(string cookie) => int.Parse(
        cookie.Split("; ").Single(part => part.StartsWith("max-age=", StringComparison.Ordinal))["max-age=".Length..],
        CultureInfo.InvariantCulture);

    private static void AssertFlowCleared(HttpResponseMessage response)
    {
        var cookie = FlowCookie(response);
        Assert.StartsWith($"{AuthCookies.GoogleFlowCookie}=;", cookie, StringComparison.Ordinal);
        Assert.Equal(0, MaxAge(cookie));
    }

    private static void AssertFailed(HttpResponseMessage response, string to)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(to, response.Headers.Location!.AbsoluteUri);
        AssertFlowCleared(response);
        Assert.Single(response.Headers.GetValues("Set-Cookie"));
    }

    private void AssertNothingFromGoogleLogged()
    {
        var logged = string.Join('\n', Logs().Select(log =>
            $"{log.Message} {string.Join(' ', log.StructuredState?.Select(pair => pair.Value) ?? [])}"));
        Assert.DoesNotContain(Subject, logged, StringComparison.Ordinal);
        Assert.DoesNotContain(GoogleStub.Email, logged, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(GoogleStub.GivenName, logged, StringComparison.Ordinal);
    }

    private Task<Session> SessionAsync(Guid sid) =>
        FromDatabaseAsync(database => database.Sessions.AsNoTracking().SingleAsync(s => s.Id == sid));
}
