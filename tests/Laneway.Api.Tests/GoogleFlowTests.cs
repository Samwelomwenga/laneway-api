using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Testing;
using Xunit;

namespace Laneway.Api.Tests;

public abstract class GoogleFlowTests : ApiTests
{
    protected const string Subject = "108204268033311374519";

    protected GoogleFlowTests(TestStack stack) : base(stack)
    {
    }

    private protected async Task<HttpResponseMessage> GetAsBrowserAsync(string route, string? cookies = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/auth/google/{route}");
        if (cookies is not null)
        {
            request.Headers.Add("Cookie", cookies);
        }

        return await Https.SendAsync(request);
    }

    private protected Task<HttpResponseMessage> FinishAsync(
        HttpResponseMessage start, string subject, string? cookies = null, GoogleProfile? profile = null) =>
        CallBackAsync(
            start, $"code={Google.IssueCode(start.Headers.Location!, subject, profile)}&state={StateOf(start)}", cookies);

    private protected async Task<HttpResponseMessage> SignInWithGoogleAsync(GoogleProfile profile)
    {
        using var start = await GetAsBrowserAsync("start");
        return await FinishAsync(start, Subject, profile: profile);
    }

    private protected static GoogleProfile TrustedProfileOf(TestUser user) => new(user.User.Email, HostedDomain: "example.com");

    private protected Task<List<ExternalLogin>> LinksAsync() =>
        FromDatabaseAsync(database => database.ExternalLogins.AsNoTracking().ToListAsync());

    private protected Task<Session> SessionAsync(Guid sid) =>
        FromDatabaseAsync(database => database.Sessions.AsNoTracking().SingleAsync(s => s.Id == sid));

    private protected void AssertRefusedFor(string reason, Guid? userId)
    {
        var logged = Assert.Single(LogsOf(AuthLog.Category, "GoogleFlowFailed"));
        Assert.Equal(reason, logged.GetStructuredStateValue("reason"));
        Assert.Equal(userId?.ToString(), logged.GetStructuredStateValue("sub"));
        AssertNothingFromGoogleLogged();
    }

    private protected Task<HttpResponseMessage> CallBackAsync(HttpResponseMessage start, string query, string? cookies = null)
    {
        var flow = FlowCookie(start).Split(';')[0];
        return GetAsBrowserAsync($"callback?{query}", cookies is null ? flow : $"{flow}; {cookies}");
    }

    private protected static string StateOf(HttpResponseMessage start) => StateOf(start.Headers.Location!);

    private protected static string StateOf(Uri authorizeUrl) =>
        QueryHelpers.ParseQuery(authorizeUrl.Query)["state"].ToString();

    private protected static async Task<Uri> UrlOfAsync(HttpResponseMessage start) =>
        (await start.ReadEnvelope<GoogleUrlDto>()).Data!.Url;

    private protected static string FlowCookie(HttpResponseMessage response) => SetCookie(response, AuthCookies.GoogleFlowCookie);

    private protected static string SetCookie(HttpResponseMessage response, string name)
    {
        var cookie = Assert.Single(
            response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith(name + "=", StringComparison.Ordinal));
        var attributes = cookie.Split("; ").Skip(1).Where(part => !part.StartsWith("max-age", StringComparison.Ordinal));
        Assert.Equal(["httponly", "path=/", "samesite=lax", "secure"], attributes.Order(StringComparer.Ordinal));
        return cookie;
    }

    private protected static int MaxAge(string cookie) => int.Parse(
        cookie.Split("; ").Single(part => part.StartsWith("max-age=", StringComparison.Ordinal))["max-age=".Length..],
        CultureInfo.InvariantCulture);

    private protected static void AssertFlowCleared(HttpResponseMessage response)
    {
        var cookie = FlowCookie(response);
        Assert.StartsWith($"{AuthCookies.GoogleFlowCookie}=;", cookie, StringComparison.Ordinal);
        Assert.Equal(0, MaxAge(cookie));
    }

    private protected static void AssertFailed(HttpResponseMessage response, string to)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(to, response.Headers.Location!.AbsoluteUri);
        AssertFlowCleared(response);
        Assert.Single(response.Headers.GetValues("Set-Cookie"));
    }

    private protected void AssertNothingFromGoogleLogged()
    {
        var logged = string.Join('\n', Logs().Select(log =>
            $"{log.Message} {string.Join(' ', log.StructuredState?.Select(pair => pair.Value) ?? [])}"));
        Assert.DoesNotContain(Subject, logged, StringComparison.Ordinal);
        Assert.DoesNotContain(GoogleStub.Email, logged, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(GoogleStub.GivenName, logged, StringComparison.Ordinal);
    }
}
