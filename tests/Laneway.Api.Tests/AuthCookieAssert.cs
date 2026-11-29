using System.Globalization;
using Xunit;

namespace Laneway.Api.Tests;

public static class AuthCookieAssert
{
    public static string Refresh(HttpResponseMessage response, TimeSpan maxAge)
    {
        var attributes = Attributes(response, AuthCookies.Refresh);
        var value = attributes[AuthCookies.Refresh];
        Assert.Matches("^lnw_rt_[A-Za-z0-9_-]{43}$", value);
        AssertMaxAge(attributes, maxAge);
        return value;
    }

    public static string Access(HttpResponseMessage response)
    {
        var attributes = Attributes(response, AuthCookies.Access);
        var value = attributes[AuthCookies.Access];
        Assert.Matches("^[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+\\.[A-Za-z0-9_-]+$", value);
        AssertMaxAge(attributes, AuthCookies.AccessMaxAge);
        return value;
    }

    public static void Cleared(HttpResponseMessage response)
    {
        foreach (var name in new[] { AuthCookies.Access, AuthCookies.Refresh })
        {
            var attributes = Attributes(response, name);
            Assert.Equal(string.Empty, attributes[name]);
            Assert.Equal("0", attributes["max-age"]);
        }
    }

    public static void Untouched(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    private static void AssertMaxAge(Dictionary<string, string> attributes, TimeSpan maxAge)
    {
        var seconds = (long)maxAge.TotalSeconds;
        Assert.InRange(long.Parse(attributes["max-age"], CultureInfo.InvariantCulture), seconds - 1, seconds);
    }

    private static Dictionary<string, string> Attributes(HttpResponseMessage response, string name)
    {
        ArgumentNullException.ThrowIfNull(response);

        var headers = response.Headers.GetValues("Set-Cookie").ToList();
        Assert.Equal(2, headers.Count);
        var header = Assert.Single(headers, h => h.StartsWith(name + "=", StringComparison.Ordinal));
        var attributes = header.Split(';', StringSplitOptions.TrimEntries)
            .Select(part => part.Split('=', 2))
            .ToDictionary(
                pair => pair[0],
                pair => pair.Length == 2 ? pair[1] : string.Empty,
                StringComparer.OrdinalIgnoreCase);

        Assert.Contains("secure", attributes.Keys);
        Assert.Contains("httponly", attributes.Keys);
        Assert.Equal("lax", attributes["samesite"], ignoreCase: true);
        Assert.Equal("/", attributes["path"]);
        Assert.DoesNotContain("domain", attributes.Keys);
        Assert.DoesNotContain("expires", attributes.Keys);
        return attributes;
    }
}
