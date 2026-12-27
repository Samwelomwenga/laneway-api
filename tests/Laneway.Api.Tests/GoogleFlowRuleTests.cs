using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleFlowRuleTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero));

    private readonly GoogleFlowCookies _cookies;

    public GoogleFlowRuleTests() => _cookies = new GoogleFlowCookies(new EphemeralDataProtectionProvider(), _time);

    [Theory]
    [InlineData("/", "/")]
    [InlineData("/boards/1?card=2#top", "/boards/1?card=2#top")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("boards", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("https://evil.example", "/")]
    public void Only_a_path_on_this_site_is_a_return_place(string? asked, string kept) =>
        Assert.Equal(kept, _cookies.Start(asked).ReturnTo);

    [Fact]
    public void A_return_place_too_long_for_the_cookie_becomes_the_root()
    {
        var longest = "/" + new string('a', GoogleFlow.ReturnToLength - 1);

        Assert.Equal(longest, _cookies.Start(longest).ReturnTo);
        Assert.Equal("/", _cookies.Start(longest + "a").ReturnTo);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("&q=1+2'")]
    [InlineData("é")]
    [InlineData("\u0001")]
    [InlineData("😀")]
    public void The_cookie_fits_in_a_browser_whatever_the_return_place_holds(string repeated)
    {
        for (var count = 100; count <= GoogleFlow.ReturnToLength; count += 100)
        {
            var asked = "/" + string.Concat(Enumerable.Repeat(repeated, count));

            Assert.InRange(_cookies.Protect(_cookies.Start(asked)).Length, 1, 4000);
        }
    }

    [Theory]
    [InlineData(GoogleReturnPlace.Profile, "/settings/profile")]
    [InlineData(GoogleReturnPlace.Email, "/settings/email")]
    [InlineData(GoogleReturnPlace.Password, "/settings/password")]
    [InlineData(GoogleReturnPlace.Leave, "/settings/leave")]
    [InlineData(GoogleReturnPlace.PendingDeletion, "/")]
    [InlineData(GoogleReturnPlace.AcceptTerms, "/")]
    public void A_confirmation_returns_to_the_screen_that_asked(GoogleReturnPlace place, string route)
    {
        var asked = new GoogleFlowSession(Guid.NewGuid(), Guid.NewGuid());

        var flow = _cookies.StartConfirm(asked, place);

        Assert.Equal((GoogleFlowPurpose.Confirm, asked, route), (flow.Purpose, flow.Session, flow.ReturnTo));
    }

    [Fact]
    public void Two_flows_share_no_secret()
    {
        var (first, second) = (_cookies.Start("/"), _cookies.Start("/"));

        Assert.Equal(6, new HashSet<string>(StringComparer.Ordinal)
        {
            first.State, first.Nonce, first.Verifier, second.State, second.Nonce, second.Verifier
        }.Count);
    }

    [Fact]
    public void The_cookie_hides_the_flow_and_gives_it_back_for_its_own_state()
    {
        var flow = _cookies.Start("/boards/1");
        var cookie = _cookies.Protect(flow);

        Assert.DoesNotContain(flow.Verifier, cookie, StringComparison.Ordinal);
        Assert.Equal(flow, _cookies.Open(cookie, flow.State));
    }

    [Fact]
    public void A_flow_dies_after_10_minutes_even_when_the_browser_keeps_the_cookie()
    {
        var flow = _cookies.Start("/");
        var cookie = _cookies.Protect(flow);

        _time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.Equal(flow, _cookies.Open(cookie, flow.State));
        _time.Advance(TimeSpan.FromSeconds(1));
        AssertRefused(GoogleFailure.ExpiredFlow, cookie, flow.State);
    }

    [Fact]
    public void A_state_from_another_flow_is_refused()
    {
        var cookie = _cookies.Protect(_cookies.Start("/"));

        AssertRefused(GoogleFailure.StateMismatch, cookie, _cookies.Start("/").State);
        AssertRefused(GoogleFailure.StateMismatch, cookie, state: null);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a cookie Laneway set")]
    public void A_missing_or_forged_cookie_is_refused(string? cookie) =>
        AssertRefused(GoogleFailure.MissingFlow, cookie, "any-state");

    private void AssertRefused(GoogleFailure failure, string? cookie, string? state) =>
        Assert.Equal(failure, Assert.Throws<GoogleFlowException>(() => _cookies.Open(cookie, state)).Failure);
}
