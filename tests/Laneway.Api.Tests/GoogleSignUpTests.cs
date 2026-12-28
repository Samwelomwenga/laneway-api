using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleSignUpTests : GoogleFlowTests
{
    private const string Photo = "https://lh3.googleusercontent.com/a/ana=s96-c";

    private const string NewPhoto = "https://lh3.googleusercontent.com/a/ana-2=s96-c";

    public GoogleSignUpTests(TestStack stack) : base(stack)
    {
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_google_user_gets_a_ticket_the_sign_up_page_reads_for_30_minutes(bool unverifiedHolder)
    {
        var user = await CreateUserAsync();
        var email = unverifiedHolder ? user.User.Email : NewEmail();
        await UnverifyAsync(user.Id);
        var before = await CountsAsync();

        using var start = await GetAsBrowserAsync("start?returnTo=%2Fboards%2F1");
        using var finish = await FinishAsync(
            start, Subject, profile: new GoogleProfile(email, HostedDomain: "example.com", FamilyName: "Waweru", Picture: Photo));

        Assert.Equal($"{ApiFactory.AllowedOrigin}/sign-up/google", finish.Headers.Location!.AbsoluteUri);
        AssertFlowCleared(finish);
        Assert.Equal(1800, MaxAge(SetCookie(finish, AuthCookies.GoogleSignUpCookie)));
        Assert.Equal(2, finish.Headers.GetValues("Set-Cookie").Count());
        Assert.Equal(before, await CountsAsync());
        var ticket = TicketFrom(finish);
        await ScheduleDeletionAsync(ActorId);
        using (var prefill = await GetAsBrowserAsync("sign-up", $"{ticket}; {AuthCookies.Access}={ActorUser.AccessToken}"))
        {
            Assert.Equal(HttpStatusCode.OK, prefill.StatusCode);
            Assert.Equal(
                new GoogleSignUpPrefillDto(email, true, GoogleStub.GivenName, "Waweru", new Uri(Photo), "/boards/1"),
                (await prefill.ReadEnvelope<GoogleSignUpPrefillDto>()).Data);
        }

        AssertNothingFromGoogleLogged();
        Time.Advance(TimeSpan.FromMinutes(30));
        using var expired = await GetAsBrowserAsync("sign-up", ticket);
        await AssertNoTicketAsync(expired, "expiredTicket");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_trusted_sign_up_makes_a_verified_user_converts_invites_and_signs_in(bool unverifiedHolder)
    {
        var email = NewEmail();
        var workspace = await CreateWorkspaceAsync("Weavers");
        await InviteAsync(workspace.Id, email);
        var holder = unverifiedHolder ? await SignUpUnverifiedAsync(email, "ana") : (Guid?)null;
        var (other, otherRefresh) = await SignUpOverHttpsAsync();
        await ScheduleDeletionAsync(other.User.Id);
        Time.Advance(TimeSpan.FromMinutes(1));
        var ticket = await TicketAsync(Trusted(email));
        var deliveries = await FromDatabaseAsync(database => database.Deliveries.CountAsync());

        using var signUp = await PostSignUpAsync(
            Body("ana", email),
            $"{ticket}; {AuthCookies.Access}={other.AccessToken}; {AuthCookies.Refresh}={otherRefresh}");

        Assert.Equal(HttpStatusCode.OK, signUp.StatusCode);
        AssertTicketCleared(signUp);
        var access = SetCookie(signUp, AuthCookies.Access).Split(';')[0].Split('=', 2)[1];
        Assert.StartsWith("lnw_rt_", SetCookie(signUp, AuthCookies.Refresh).Split('=', 2)[1], StringComparison.Ordinal);
        using var profile = await SendWithTokenAsync(HttpMethod.Get, "/api/v1/profile", access);
        var user = (await profile.ReadEnvelope<UserDto>()).Data!;
        Assert.Equal(("ana", email, "Ana", "Waweru"), (user.Username, user.Email, user.FirstName, user.LastName));
        Assert.Equal(unverifiedHolder, holder == user.Id);
        await AssertOnlyGoogleSignsInAsync(user.Id, verified: true);
        var stored = await UserAsync(email);
        Assert.Equal((0, null, null), (stored.FailedSignInCount, stored.LastFailedSignInAt, stored.SignInBlockedUntil));
        Assert.True(await FromDatabaseAsync(database => database.WorkspaceMembers
            .AnyAsync(m => m.UserId == user.Id && m.WorkspaceId == workspace.Id)));
        Assert.False(await FromDatabaseAsync(database => database.AuthTokens.AnyAsync(t => t.UserId == user.Id)));
        Assert.Equal(
            SessionEndReason.Replaced,
            await FromDatabaseAsync(database => database.Sessions
                .Where(s => s.Id == SessionOf(other.AccessToken)).Select(s => s.EndReason).SingleAsync()));
        Assert.Equal(deliveries, await FromDatabaseAsync(database => database.Deliveries.CountAsync()));
        AssertNothingFromGoogleLogged();
    }

    [Theory]
    [InlineData(null, Photo, NewPhoto)]
    [InlineData(false, null, null)]
    public async Task A_kept_google_photo_follows_later_sign_ins_and_a_removed_one_stays_removed(
        bool? keepPhoto, string? signedUpWith, string? afterSignIn)
    {
        var profile = Trusted(NewEmail());
        var body = Fields(Body("ana", profile.Email));
        if (keepPhoto is { } keep)
        {
            body["keepPhoto"] = keep;
        }

        using var signUp = await PostSignUpAsync(body, await TicketAsync(profile with { Picture = Photo }));

        Assert.Equal(HttpStatusCode.OK, signUp.StatusCode);
        Assert.Equal(signedUpWith, (await UserAsync(profile.Email)).ProfilePictureUrl?.AbsoluteUri);
        using var signIn = await SignInWithGoogleAsync(profile with { Picture = NewPhoto });
        Assert.Equal($"{ApiFactory.AllowedOrigin}/", signIn.Headers.Location!.AbsoluteUri);
        Assert.Equal(afterSignIn, (await UserAsync(profile.Email)).ProfilePictureUrl?.AbsoluteUri);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_untrusted_sign_up_makes_an_unverified_user_and_emails_them_the_link(bool unverifiedHolder)
    {
        var email = NewEmail();
        var holder = unverifiedHolder ? await SignUpUnverifiedAsync(email, "ana") : (Guid?)null;
        Time.Advance(TimeSpan.FromMinutes(1));

        using var signUp = await PostSignUpAsync(Body("ana", email), await TicketAsync(new GoogleProfile(email)));

        Assert.Equal(HttpStatusCode.Accepted, signUp.StatusCode);
        AssertTicketCleared(signUp);
        Assert.Single(signUp.Headers.GetValues("Set-Cookie"));
        var user = await UserAsync(email);
        Assert.Equal("ana", user.Username);
        Assert.Equal(unverifiedHolder, holder == user.Id);
        await AssertOnlyGoogleSignsInAsync(user.Id, verified: false);
        var sends = await Brevo.AwaitSendsAsync(unverifiedHolder ? 2 : 1);
        using var verify = await VerifyEmailAsync(sends[^1].TokenFrom(AppRoutes.VerifyEmail));
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        using var signIn = await SignInWithGoogleAsync(new GoogleProfile(email));
        Assert.Equal($"{ApiFactory.AllowedOrigin}/", signIn.Headers.Location!.AbsoluteUri);
    }

    [Fact]
    public async Task An_untrusted_sign_up_on_a_capped_address_answers_the_same_and_keeps_its_user()
    {
        var email = NewEmail();
        var holder = await SignUpUnverifiedAsync(email);
        for (var resend = 0; resend < 4; resend++)
        {
            using var sent = await ResendVerificationAsync(email);
        }

        using var signUp = await PostSignUpAsync(Body("ana", email), await TicketAsync(new GoogleProfile(email)));

        Assert.Equal(HttpStatusCode.Accepted, signUp.StatusCode);
        var user = await UserAsync(email);
        Assert.Equal(holder, user.Id);
        Assert.NotEqual("ana", user.Username);
        Assert.Empty(await LinksAsync());
        Assert.Equal(5, await FromDatabaseAsync(database => database.Deliveries.CountAsync()));
    }

    [Theory]
    [InlineData(true, "identityLinked")]
    [InlineData(false, "emailInUse")]
    public async Task A_sign_up_whose_identity_or_email_was_taken_meanwhile_gets_409_and_loses_its_ticket(
        bool identityTaken, string reason)
    {
        var email = NewEmail();
        var ticket = await TicketAsync(Trusted(email));
        await (identityTaken ? LinkGoogleAsync(ActorId, Subject) : ChangeEmailAsync(ActorId, email));
        var before = await CountsAsync();

        using var signUp = await PostSignUpAsync(Body(ActorUser.User.Username, email), ticket);

        await AssertTakenAsync(signUp, reason, ActorId);
        Assert.Equal(before, await CountsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_loser_of_two_sign_ups_at_once_gets_409(bool unverifiedHolder)
    {
        var email = NewEmail();
        var holder = unverifiedHolder ? await SignUpUnverifiedAsync(email) : (Guid?)null;
        var ticket = await TicketAsync(new GoogleProfile(email));
        await using var scope = Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        var winner = holder ?? Guid.NewGuid();
        if (unverifiedHolder)
        {
            await database.TryLockUserAsync(winner);
        }
        else
        {
            var user = UserRules.Create(
                new NewUser("ana", email, "Ana", "Waweru", null, null, "en-US", "UTC", null, null), "hash", StoredNow());
            winner = user.Id;
            database.Users.Add(user);
        }

        database.ExternalLogins.Add(ExternalLogin.Google(winner, Subject, StoredNow()));
        await database.SaveChangesAsync();

        var signingUp = PostSignUpAsync(Body("ana", email), ticket);
        await WaitForLockWaitAsync();
        await transaction.CommitAsync();
        using var signUp = await signingUp;

        await AssertTakenAsync(signUp, "identityLinked", winner);
        Assert.Equal(winner, Assert.Single(await LinksAsync()).UserId);
    }

    [Fact]
    public async Task A_taken_username_or_a_bad_field_keeps_the_ticket()
    {
        var email = NewEmail();
        var ticket = await TicketAsync(Trusted(email));

        using var taken = await PostSignUpAsync(Body(ActorUser.User.Username, email), ticket);
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("username", Assert.Single(await taken.ReadErrors()).Field);
        AuthCookieAssert.Untouched(taken);
        var stale = Fields(Body("ana", email));
        stale["termsVersion"] = "2020-01-01";
        stale["ageConfirmed"] = false;
        using var refused = await PostSignUpAsync(stale, ticket);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(
            [("ageConfirmed", ErrorCodes.Required), ("termsVersion", ErrorCodes.StaleTerms)],
            (await refused.ReadErrors()).Select(error => (error.Field!, error.Code)).Order());
        AuthCookieAssert.Untouched(refused);

        using var signUp = await PostSignUpAsync(Body("ana", email), ticket);
        Assert.Equal(HttpStatusCode.OK, signUp.StatusCode);
    }

    [Fact]
    public async Task A_page_that_shows_another_email_than_the_ticket_gets_409_and_keeps_the_ticket()
    {
        var (shown, picked) = (NewEmail(), NewEmail());
        var ticket = await TicketAsync(Trusted(picked));
        var before = await CountsAsync();

        using var refused = await PostSignUpAsync(Body("ana", shown), ticket);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var error = Assert.Single(await refused.ReadErrors());
        Assert.Equal((null, ErrorCodes.GoogleSignUpReplaced), (error.Field, error.Code));
        AuthCookieAssert.Untouched(refused);
        Assert.Equal(before, await CountsAsync());
        Assert.Equal(
            "ticketReplaced", LogsOf(AuthLog.Category, "GoogleFlowFailed")[^1].GetStructuredStateValue("reason"));
        using var signUp = await PostSignUpAsync(Body("ana", picked.ToUpperInvariant()), ticket);
        Assert.Equal(HttpStatusCode.OK, signUp.StatusCode);
        Assert.Equal("ana", (await UserAsync(picked)).Username);
    }

    [Fact]
    public async Task Sign_ups_with_google_and_a_password_share_one_limit_and_need_a_ticket()
    {
        using var noTicket = await PostSignUpAsync(Body("ana", NewEmail()), cookies: null);
        await AssertNoTicketAsync(noTicket, "missingTicket");
        for (var request = 0; request < 9; request++)
        {
            using var _ = await PostOverHttpsAsync("/api/v1/auth/sign-up", new { });
        }

        using var limited = await PostSignUpAsync(Body("ana", NewEmail()), cookies: null);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    private async Task AssertNoTicketAsync(HttpResponseMessage response, string reason)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var error = Assert.Single(await response.ReadErrors());
        Assert.Equal((null, ErrorCodes.NoGoogleSignUp), (error.Field, error.Code));
        Assert.Equal(reason, LogsOf(AuthLog.Category, "GoogleFlowFailed")[^1].GetStructuredStateValue("reason"));
    }

    private static object Body(string username, string email) => new
    {
        username,
        email,
        firstName = "Ana",
        lastName = "Waweru",
        language = "en-US",
        timeZone = "Africa/Nairobi",
        termsVersion = LegalVersions.Terms,
        ageConfirmed = true
    };

    private static GoogleProfile Trusted(string email) => new(email, HostedDomain: "example.com");

    private Task<HttpResponseMessage> PostSignUpAsync(object body, string? cookies) =>
        PostOverHttpsAsync("/api/v1/auth/google/sign-up", body, cookies: cookies);

    private async Task<string> TicketAsync(GoogleProfile profile)
    {
        using var finish = await SignInWithGoogleAsync(profile);
        return TicketFrom(finish);
    }

    private async Task<Guid> SignUpUnverifiedAsync(string email, string? username = null)
    {
        using var signUp = await SignUpAsync(SignUpBody(email, username: username));
        Assert.Equal(HttpStatusCode.Accepted, signUp.StatusCode);
        var id = (await UserAsync(email)).Id;
        await FromDatabaseAsync(database =>
        {
            database.PasswordHistory.Add(PasswordHistoryEntry.Of(id, "old-hash", StoredNow()));
            return database.SaveChangesAsync();
        });
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == id)
            .ExecuteUpdateAsync(set => set
                .SetProperty(u => u.FailedSignInCount, 5)
                .SetProperty(u => u.LastFailedSignInAt, StoredNow())
                .SetProperty(u => u.SignInBlockedUntil, StoredNow() + TimeSpan.FromMinutes(15))));
        return id;
    }

    private Task InviteAsync(Guid workspaceId, string email) => FromDatabaseAsync(database =>
    {
        database.Invites.Add(new Invite
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Email = email,
            Role = "Normal",
            InvitedBy = ActorId,
            CreatedAt = StoredNow(),
            ExpiresAt = StoredNow() + Invites.Lifetime,
            EmailedAt = StoredNow()
        });
        return database.SaveChangesAsync();
    });

    private Task ChangeEmailAsync(Guid userId, string email) =>
        FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.Email, email)));

    private Task<User> UserAsync(string email) =>
        FromDatabaseAsync(database => database.Users.AsNoTracking().SingleAsync(u => u.Email == email));

    private async Task AssertOnlyGoogleSignsInAsync(Guid userId, bool verified)
    {
        var user = await FromDatabaseAsync(database => database.Users.AsNoTracking().SingleAsync(u => u.Id == userId));
        Assert.Equal((null, verified, StoredNow()), (user.PasswordHash, user.Verified, user.AgeConfirmedAt));
        var link = Assert.Single(await LinksAsync());
        Assert.Equal((userId, Subject, StoredNow()), (link.UserId, link.Subject, link.LinkedAt));
        var acceptance = Assert.Single(await FromDatabaseAsync(database => database.TermsAcceptances
            .AsNoTracking().Where(a => a.UserId == userId).ToListAsync()));
        Assert.Equal((LegalVersions.Terms, StoredNow()), (acceptance.TermsVersion, acceptance.AcceptedAt));
        Assert.False(await FromDatabaseAsync(database => database.PasswordHistory.AnyAsync(h => h.UserId == userId)));
        Assert.Contains(
            LogsOf(AuthLog.Category, "SignUp"), log => log.GetStructuredStateValue("sub") == userId.ToString());
    }

    private async Task AssertTakenAsync(HttpResponseMessage response, string reason, Guid userId)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = Assert.Single(await response.ReadErrors());
        Assert.Equal((null, ErrorCodes.Duplicate), (error.Field, error.Code));
        AssertTicketCleared(response);
        Assert.Single(response.Headers.GetValues("Set-Cookie"));
        AssertRefusedFor(reason, userId);
    }

    private static void AssertTicketCleared(HttpResponseMessage response)
    {
        var cookie = SetCookie(response, AuthCookies.GoogleSignUpCookie);
        Assert.StartsWith($"{AuthCookies.GoogleSignUpCookie}=;", cookie, StringComparison.Ordinal);
        Assert.Equal(0, MaxAge(cookie));
    }

    private static string TicketFrom(HttpResponseMessage finish) =>
        SetCookie(finish, AuthCookies.GoogleSignUpCookie).Split(';')[0];

    private Task ScheduleDeletionAsync(Guid userId) =>
        FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, StoredNow() + TimeSpan.FromDays(14))));

    private Task UnverifyAsync(Guid userId) =>
        FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.Verified, false)));

    private Task<(int Users, int Links, int Sessions, int Acceptances)> CountsAsync() =>
        FromDatabaseAsync(async database => (
            await database.Users.CountAsync(),
            await database.ExternalLogins.CountAsync(),
            await database.Sessions.CountAsync(),
            await database.TermsAcceptances.CountAsync()));
}
