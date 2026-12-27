namespace Laneway.Api;

public sealed record Browser(string? UserAgent, string? RefreshToken)
{
    public static Browser Of(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return new Browser(request.Headers.UserAgent.ToString(), AuthCookies.ReadRefresh(request));
    }
}
