namespace Laneway.Api;

public static class AuthCookies
{
    public const string Access = "__Host-Http-lnw_access";

    public const string Refresh = "__Host-Http-lnw_refresh";

    public const string GoogleFlowCookie = "__Host-Http-lnw_google_flow";

    public const string GoogleSignUpCookie = "__Host-Http-lnw_google_sign_up";

    public static readonly TimeSpan AccessMaxAge = AccessTokens.Lifetime - TimeSpan.FromSeconds(60);

    public static string? ReadAccess(HttpRequest request) => Read(request, Access);

    public static string? ReadRefresh(HttpRequest request) => Read(request, Refresh);

    public static string? ReadGoogleFlow(HttpRequest request) => Read(request, GoogleFlowCookie);

    public static string? ReadGoogleSignUp(HttpRequest request) => Read(request, GoogleSignUpCookie);

    public static bool AnyOn(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return request.Cookies.ContainsKey(Access) || request.Cookies.ContainsKey(Refresh);
    }

    public static void Write(HttpResponse response, AuthCookiesChange change)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(change);

        if (change.Access is { } access)
        {
            response.Cookies.Append(Access, access, Options(change.AccessMaxAge));
        }

        if (change.Refresh is { } refresh)
        {
            response.Cookies.Append(Refresh, refresh, Options(change.RefreshMaxAge));
        }
    }

    public static void WriteGoogleFlow(HttpResponse response, string value)
    {
        ArgumentNullException.ThrowIfNull(response);

        response.Cookies.Append(GoogleFlowCookie, value, Options(GoogleFlow.Lifetime));
    }

    public static void ClearGoogleFlow(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        response.Cookies.Append(GoogleFlowCookie, string.Empty, Options(TimeSpan.Zero));
    }

    public static void WriteGoogleSignUp(HttpResponse response, string value)
    {
        ArgumentNullException.ThrowIfNull(response);

        response.Cookies.Append(GoogleSignUpCookie, value, Options(GoogleSignUpTicket.Lifetime));
    }

    public static void ClearGoogleSignUp(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        response.Cookies.Append(GoogleSignUpCookie, string.Empty, Options(TimeSpan.Zero));
    }

    public static void ClearOldGoogleSignUp(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);

        if (ReadGoogleSignUp(http.Request) is not null)
        {
            ClearGoogleSignUp(http.Response);
        }
    }

    private static string? Read(HttpRequest request, string name)
    {
        ArgumentNullException.ThrowIfNull(request);

        var value = request.Cookies[name];
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static CookieOptions Options(TimeSpan maxAge) => new()
    {
        Secure = true,
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        MaxAge = maxAge < TimeSpan.Zero ? TimeSpan.Zero : maxAge
    };
}

public sealed class AuthCookiesChange
{
    private AuthCookiesChange(string? access, TimeSpan accessMaxAge, string? refresh, TimeSpan refreshMaxAge)
    {
        Access = access;
        AccessMaxAge = accessMaxAge;
        Refresh = refresh;
        RefreshMaxAge = refreshMaxAge;
    }

    public static AuthCookiesChange None { get; } = new(null, TimeSpan.Zero, null, TimeSpan.Zero);

    public static AuthCookiesChange Cleared { get; } = new(string.Empty, TimeSpan.Zero, string.Empty, TimeSpan.Zero);

    public string? Access { get; }

    public TimeSpan AccessMaxAge { get; }

    public string? Refresh { get; }

    public TimeSpan RefreshMaxAge { get; }

    public static AuthCookiesChange SignedIn(string access, string refresh, TimeSpan sessionLeft) =>
        new(access, sessionLeft < AuthCookies.AccessMaxAge ? sessionLeft : AuthCookies.AccessMaxAge, refresh, sessionLeft);
}
