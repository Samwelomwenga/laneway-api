using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Laneway.Api.Tests;

[Collection(ApiCollection.Name)]
public class CookieAuthTests : ApiTests
{
    private static readonly object Workspace = new { name = "Design", visibility = "Public" };

    public CookieAuthTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Sign_in_puts_the_access_token_in_a_cookie_and_not_the_body()
    {
        var email = (await SignUpOverHttpsAsync()).SignedUp.User.Email;

        using var response = await PostOverHttpsAsync("/api/v1/auth/sign-in", new { email, password = SignUpPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertNoTokenInBodyAsync(response, AuthCookieAssert.Access(response));
        AuthCookieAssert.Refresh(response, Session.AbsoluteLifetime);
    }

    [Fact]
    public async Task Refresh_puts_the_access_token_in_a_cookie_and_not_the_body()
    {
        var (_, cookie) = await SignUpOverHttpsAsync();

        using var response = await RefreshAsync(cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertNoTokenInBodyAsync(response, AuthCookieAssert.Access(response));
        AuthCookieAssert.Refresh(response, Session.AbsoluteLifetime);
    }

    [Fact]
    public async Task A_request_with_only_the_access_cookie_authenticates()
    {
        using var response = await SendWithCookieAsync(HttpMethod.Get, "/api/v1/profile", AuthCookies.Access);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ActorUser.User.Id, (await response.ReadEnvelope<UserDto>()).Data!.Id);
    }

    [Fact]
    public async Task A_bad_authorization_header_wins_over_a_good_access_cookie()
    {
        using var response = await SendWithCookieAsync(
            HttpMethod.Get, "/api/v1/profile", AuthCookies.Access, authorization: "Bearer not-a-token");

        await AssertChallengedAsync(response);
    }

    [Fact]
    public async Task A_cookie_write_without_the_csrf_header_gets_403()
    {
        using var response = await SendWithCookieAsync(HttpMethod.Post, "/api/v1/workspaces", AuthCookies.Access, Workspace);

        await AssertCsrfRejectedAsync(response);
    }

    [Fact]
    public async Task A_cookie_write_with_the_csrf_header_passes()
    {
        using var response = await SendWithCookieAsync(
            HttpMethod.Post, "/api/v1/workspaces", AuthCookies.Access, Workspace, csrf: true);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_refresh_cookie_alone_makes_a_write_need_the_csrf_header()
    {
        using var response = await SendWithCookieAsync(
            HttpMethod.Post, "/api/v1/auth/forgot-password", AuthCookies.Refresh, new { email = NewEmail() });

        await AssertCsrfRejectedAsync(response);
    }

    [Fact]
    public async Task A_bearer_write_with_no_cookie_needs_no_csrf_header()
    {
        using var response = await SendWithTokenAsync(HttpMethod.Post, "/api/v1/workspaces", ActorUser.AccessToken, Workspace);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_bearer_write_with_a_cookie_too_needs_no_csrf_header()
    {
        using var response = await SendWithCookieAsync(
            HttpMethod.Post,
            "/api/v1/workspaces",
            AuthCookies.Access,
            Workspace,
            authorization: $"Bearer {ActorUser.AccessToken}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public void The_access_cookie_never_outlives_the_session()
    {
        var change = AuthCookiesChange.SignedIn("access", "refresh", TimeSpan.FromMinutes(5));

        Assert.Equal(TimeSpan.FromMinutes(5), change.AccessMaxAge);
        Assert.Equal(TimeSpan.FromMinutes(5), change.RefreshMaxAge);
    }

    [Fact]
    public void The_access_cookie_goes_missing_a_minute_before_the_token_expires()
    {
        var change = AuthCookiesChange.SignedIn("access", "refresh", Session.AbsoluteLifetime);

        Assert.Equal(AccessTokens.Lifetime - TimeSpan.FromMinutes(1), change.AccessMaxAge);
    }

    private async Task<HttpResponseMessage> SendWithCookieAsync(
        HttpMethod method,
        string path,
        string cookie,
        object? body = null,
        bool csrf = false,
        string? authorization = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        var value = cookie == AuthCookies.Access ? ActorUser.AccessToken : "lnw_rt_unused";
        request.Headers.Add("Cookie", $"{cookie}={value}");
        if (csrf)
        {
            request.Headers.Add(CsrfCheck.Header, "1");
        }

        if (authorization is not null)
        {
            request.Headers.Authorization = AuthenticationHeaderValue.Parse(authorization);
        }

        return await Https.SendAsync(request);
    }

    private static async Task AssertNoTokenInBodyAsync(HttpResponseMessage response, string accessToken)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(accessToken, raw, StringComparison.Ordinal);
        Assert.False(JsonDocument.Parse(raw).RootElement.GetProperty("data").TryGetProperty("accessToken", out _));
    }

    private static async Task AssertCsrfRejectedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var error = Assert.Single((await response.ReadEnvelope<object>()).Errors!);
        Assert.Equal(ErrorCodes.CsrfRejected, error.Code);
    }
}
