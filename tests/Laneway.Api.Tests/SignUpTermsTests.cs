using System.Net;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Laneway.Api.Tests;

public class SignUpTermsTests : ApiTests
{
    public SignUpTermsTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task A_sign_up_records_one_terms_acceptance_and_when_the_age_was_confirmed()
    {
        var email = NewEmail();
        var now = StoredNow();

        using var signUp = await SignUpAsync(SignUpBody(email));

        Assert.Equal(HttpStatusCode.Accepted, signUp.StatusCode);
        var user = await UserByEmailAsync(email);
        Assert.Equal(now, user.AgeConfirmedAt);
        var acceptance = Assert.Single(await AcceptancesOfAsync(user.Id));
        Assert.Equal(
            (new DateOnly(2026, 12, 23), new DateOnly(2026, 12, 23), now),
            (acceptance.TermsVersion, acceptance.PrivacyPolicyVersion, acceptance.AcceptedAt));
    }

    [Fact]
    public async Task A_sign_up_that_takes_over_an_unverified_address_replaces_its_acceptance()
    {
        var email = NewEmail();
        using var squatter = await SignUpAsync(SignUpBody(email, "copper lantern meadow", "squatter"));
        Time.Advance(TimeSpan.FromHours(1));

        using var owner = await SignUpAsync(SignUpBody(email, username: "owner"));

        Assert.Equal(HttpStatusCode.Accepted, owner.StatusCode);
        var user = await UserByEmailAsync(email);
        var now = StoredNow();
        Assert.Equal(now, user.AgeConfirmedAt);
        Assert.Equal(now, Assert.Single(await AcceptancesOfAsync(user.Id)).AcceptedAt);
    }

    [Fact]
    public async Task A_sign_up_with_a_verified_users_email_records_nothing_for_them()
    {
        var before = await AcceptancesOfAsync(ActorId);

        using var signUp = await SignUpAsync(SignUpBody(ActorUser.User.Email));

        Assert.Equal(HttpStatusCode.Accepted, signUp.StatusCode);
        Assert.Equal(before.Count, (await AcceptancesOfAsync(ActorId)).Count);
    }

    [Fact]
    public async Task A_sign_up_with_old_terms_is_staleTerms_and_creates_no_user()
    {
        var email = NewEmail();
        var body = Fields(SignUpBody(email));
        body["termsVersion"] = "2026-12-22";

        using var signUp = await SignUpAsync(body);

        Assert.Equal(HttpStatusCode.BadRequest, signUp.StatusCode);
        var error = Assert.Single(await signUp.ReadErrors());
        Assert.Equal(("termsVersion", ErrorCodes.StaleTerms), (error.Field, error.Code));
        Assert.False(await FromDatabaseAsync(database => database.Users.AnyAsync(user => user.Email == email)));
    }

    private DateTime StoredNow()
    {
        var ticks = Time.GetUtcNow().UtcTicks;
        return new DateTime(ticks - ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }

    private Task<User> UserByEmailAsync(string email) =>
        FromDatabaseAsync(database => database.Users.AsNoTracking().SingleAsync(u => u.Email == email));

    private Task<List<TermsAcceptance>> AcceptancesOfAsync(Guid userId) =>
        FromDatabaseAsync(database => database.TermsAcceptances
            .Where(acceptance => acceptance.UserId == userId)
            .OrderBy(acceptance => acceptance.AcceptedAt)
            .ToListAsync());
}
