using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleSignUpTicketRuleTests
{
    private const string Photo = "https://lh3.googleusercontent.com/a/ana=s96-c";

    private static readonly GoogleIdentity Ana = new(
        "google-sub-1", "ana@gmail.com", EmailVerified: true, HostedDomain: null, "Ana", "Waweru", Photo);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero));

    private readonly GoogleSignUpTickets _tickets;

    public GoogleSignUpTicketRuleTests() =>
        _tickets = new GoogleSignUpTickets(new EphemeralDataProtectionProvider(), _time);

    [Fact]
    public void The_cookie_hides_the_ticket_and_gives_it_back()
    {
        var cookie = _tickets.Protect(_tickets.Issue(Ana, "/boards/1"));

        Assert.DoesNotContain("ana@gmail.com", cookie, StringComparison.Ordinal);
        Assert.Equal(
            new GoogleSignUpTicket(
                "google-sub-1", "ana@gmail.com", EmailTrusted: true, "Ana", "Waweru", new Uri(Photo), "/boards/1",
                new DateTime(2026, 12, 26, 12, 30, 0, DateTimeKind.Utc)),
            _tickets.Open(cookie));
    }

    [Fact]
    public void A_ticket_dies_after_30_minutes_even_when_the_browser_keeps_the_cookie()
    {
        var cookie = _tickets.Protect(_tickets.Issue(Ana, "/"));

        _time.Advance(TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(1));
        Assert.Equal("google-sub-1", _tickets.Open(cookie).Subject);
        _time.Advance(TimeSpan.FromSeconds(1));
        AssertRefused(GoogleFailure.ExpiredTicket, cookie);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a cookie Laneway set")]
    public void A_missing_or_forged_cookie_is_refused(string? cookie) =>
        AssertRefused(GoogleFailure.MissingTicket, cookie);

    [Fact]
    public void A_flow_cookie_is_not_a_ticket()
    {
        var protection = new EphemeralDataProtectionProvider();
        var flows = new GoogleFlowCookies(protection, _time);

        var refused = Assert.Throws<GoogleFlowException>(
            () => new GoogleSignUpTickets(protection, _time).Open(flows.Protect(flows.Start("/"))));

        Assert.Equal(GoogleFailure.MissingTicket, refused.Failure);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void An_identity_with_no_email_gets_no_ticket(string? email) => AssertNoTicketFor(email);

    [Fact]
    public void An_email_too_long_to_store_gets_no_ticket()
    {
        const string domain = "@example.com";

        Assert.Equal(255, _tickets.Issue(Ana with { Email = new string('a', 243) + domain }, "/").Email.Length);
        AssertNoTicketFor(new string('a', 244) + domain);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("not a url", null)]
    [InlineData("/a/ana", null)]
    [InlineData("http://lh3.googleusercontent.com/a/ana", null)]
    [InlineData(Photo, Photo)]
    public void Only_an_https_photo_is_kept(string? picture, string? kept) =>
        Assert.Equal(kept, _tickets.Issue(Ana with { Picture = picture }, "/").PhotoUrl?.AbsoluteUri);

    [Fact]
    public void A_name_too_long_for_the_form_is_cut_without_splitting_a_character()
    {
        var ticket = _tickets.Issue(
            Ana with { GivenName = new string('a', 51), FamilyName = new string('b', 49) + "😀" }, "/");

        Assert.Equal((new string('a', 50), new string('b', 49)), (ticket.FirstName, ticket.LastName));
    }

    [Fact]
    public void A_ticket_too_big_for_a_browser_loses_its_photo_first_and_then_its_return_place()
    {
        var returnTo = "/" + new string('a', GoogleFlow.ReturnToLength - 1);
        var longPhoto = Ana with { Picture = "https://lh3.googleusercontent.com/" + new string('p', 3000) };

        var noPhoto = OpenedInABrowser(_tickets.Issue(longPhoto, returnTo));
        var smallest = OpenedInABrowser(_tickets.Issue(
            longPhoto with
            {
                Subject = new string('9', 255),
                Email = string.Concat(Enumerable.Repeat("😀", 121)) + "@example.com",
                GivenName = string.Concat(Enumerable.Repeat("😀", 25)),
                FamilyName = string.Concat(Enumerable.Repeat("😀", 25))
            },
            returnTo));

        Assert.Equal((null, returnTo), (noPhoto.PhotoUrl, noPhoto.ReturnTo));
        Assert.Equal((null, "/"), (smallest.PhotoUrl, smallest.ReturnTo));
    }

    private GoogleSignUpTicket OpenedInABrowser(GoogleSignUpTicket ticket)
    {
        var cookie = _tickets.Protect(ticket);
        Assert.InRange(cookie.Length, 1, 4000);
        return _tickets.Open(cookie);
    }

    private void AssertNoTicketFor(string? email) => Assert.Equal(
        GoogleFailure.UnusableEmail,
        Assert.Throws<GoogleFlowException>(() => _tickets.Issue(Ana with { Email = email }, "/")).Failure);

    private void AssertRefused(GoogleFailure failure, string? cookie) =>
        Assert.Equal(failure, Assert.Throws<GoogleFlowException>(() => _tickets.Open(cookie)).Failure);
}
