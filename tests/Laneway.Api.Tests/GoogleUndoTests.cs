using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleUndoTests : GoogleFlowTests
{
    private const string AddedPassword = "quiet harbor lantern";

    private const string Undo = "/api/v1/auth/google/undo-email-change";

    private const string Page = ApiFactory.AllowedOrigin + "/undo-email-change";

    public GoogleUndoTests(TestStack stack) : base(stack)
    {
    }

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(false, 7, true)]
    [InlineData(false, 8, false)]
    [InlineData(false, null, false)]
    public async Task A_change_remembers_if_the_user_had_a_password_in_the_7_days_before_they_asked(
        bool hasPassword, int? replacedDaysAgo, bool remembered)
    {
        if (!hasPassword)
        {
            await UseGoogleOnlyAsync();
        }

        if (replacedDaysAgo is { } days)
        {
            await FromDatabaseAsync(database =>
            {
                database.PasswordHistory.Add(
                    PasswordHistoryEntry.Of(ActorId, "old-hash", StoredNow() - TimeSpan.FromDays(days)));
                return database.SaveChangesAsync();
            });
        }

        var confirmToken = await AskToChangeEmailAsync(NewEmail(), hasPassword ? TestUser.Password : null);
        Assert.Equal((AuthTokenKind.ChangeEmail, remembered), await RememberedAsync());
        if (!hasPassword)
        {
            await AddPasswordAsync();
        }

        await ConfirmEmailChangeAsync(confirmToken);

        Assert.Equal((AuthTokenKind.Undo, remembered), await RememberedAsync());
    }

    [Fact]
    public async Task Unlinking_waits_until_no_change_or_undo_needs_google()
    {
        await UseGoogleOnlyAsync();
        await AddPasswordAsync();
        await AssertUnlinkWaitsAsync(StoredNow() + TimeSpan.FromDays(7));

        Time.Advance(TimeSpan.FromDays(7) - TimeSpan.FromHours(1));
        var confirmToken = await AskToChangeEmailAsync(NewEmail(), AddedPassword);
        Assert.Equal(StoredNow() + AuthToken.ChangeEmailLifetime, await UnlinkableAtAsync());
        await ConfirmEmailChangeAsync(confirmToken);
        await AssertUnlinkWaitsAsync(StoredNow() + AuthToken.UndoLifetime);
        Assert.Single(await LinksAsync());

        Time.Advance(AuthToken.UndoLifetime);
        Assert.Null(await UnlinkableAtAsync());
        using var unlinked = await UnlinkAsync();

        Assert.Equal(HttpStatusCode.NoContent, unlinked.StatusCode);
    }

    [Fact]
    public async Task A_password_added_in_settings_undoes_an_email_change_only_after_7_days()
    {
        await UseGoogleOnlyAsync();
        await AddPasswordAsync();
        using (var changed = await PostAsync(
            "/api/v1/auth/change-password",
            new { currentPassword = AddedPassword, newPassword = "violet canyon whistle" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        }

        Time.Advance(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        await AskToChangeEmailAsync(NewEmail(), "violet canyon whistle");
        Assert.Equal((AuthTokenKind.ChangeEmail, false), await RememberedAsync());

        Time.Advance(TimeSpan.FromMinutes(1));
        await AskToChangeEmailAsync(NewEmail(), "violet canyon whistle");
        Assert.Equal((AuthTokenKind.ChangeEmail, true), await RememberedAsync());
    }

    [Fact]
    public async Task A_password_reset_ends_the_7_day_wait()
    {
        await UseGoogleOnlyAsync();
        await AddPasswordAsync();
        using var forgot = await ForgotPasswordAsync(ActorUser.User.Email);
        var token = (await Brevo.AwaitEmailAsync(ActorUser.User.Email, "ResetPassword")).TokenFrom(AppRoutes.ResetPassword);
        using var reset = await ResetPasswordAsync(token, "violet canyon whistle");
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        Assert.Null(await UnlinkableAtAsync());
        await AskToChangeEmailAsync(NewEmail(), "violet canyon whistle");

        Assert.Equal((AuthTokenKind.ChangeEmail, true), await RememberedAsync());
    }

    [Fact]
    public async Task Unlinking_sees_an_undo_link_made_while_it_waited()
    {
        await UseGoogleOnlyAsync();
        await AddPasswordAsync();
        Time.Advance(TimeSpan.FromDays(7));
        await using var confirming = Services.CreateAsyncScope();
        var database = confirming.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(ActorId);
        var (undo, _) = AuthToken.Issue(ActorId, AuthTokenKind.Undo, AuthToken.UndoLifetime, StoredNow(), NewEmail());
        undo.HadRecentPassword = false;
        database.AuthTokens.Add(undo);
        await database.SaveChangesAsync();

        var unlinking = UnlinkAsync();
        await WaitForLockWaitAsync();
        await transaction.CommitAsync();
        using var refused = await unlinking;

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Single(await LinksAsync());
    }

    [Fact]
    public async Task A_change_that_expires_while_its_confirm_waits_does_not_happen()
    {
        await UseGoogleOnlyAsync();
        var token = await AskToChangeEmailAsync(NewEmail());
        await using var unlinking = Services.CreateAsyncScope();
        var database = unlinking.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(ActorId);

        var confirming = SendAnonymousAsync(HttpMethod.Post, "/api/v1/auth/confirm-email-change", new { token });
        await WaitForLockWaitAsync();
        Time.Advance(AuthToken.ChangeEmailLifetime);
        await transaction.CommitAsync();
        using var refused = await confirming;

        await AssertInvalidTokenAsync(refused);
    }

    [Fact]
    public async Task A_stranger_undoing_their_own_second_change_cannot_stop_the_undo()
    {
        await UseGoogleOnlyAsync();
        var middle = NewEmail();
        var ownersLink = await UndoTokenAsync(middle);
        Time.Advance(TimeSpan.FromMinutes(1));
        await AddPasswordAsync();
        await ConfirmEmailChangeAsync(await AskToChangeEmailAsync(NewEmail(), AddedPassword));
        var strangersLink = (await Brevo.AwaitEmailAsync(middle, "EmailChanged")).TokenFrom(AppRoutes.UndoEmailChange);
        using var attack = await StartUndoAsync(strangersLink);
        using var attacked = await FinishUndoAsync(attack, await UrlOfAsync(attack));
        Assert.Equal($"{Page}?googleUndone=1", attacked.Headers.Location!.AbsoluteUri);

        using var start = await StartUndoAsync(ownersLink);
        using var finish = await FinishUndoAsync(start, await UrlOfAsync(start));

        Assert.Equal($"{Page}?googleUndone=1", finish.Headers.Location!.AbsoluteUri);
    }

    [Fact]
    public async Task A_stranger_who_changes_the_email_and_adds_a_password_cannot_stop_the_undo()
    {
        await UseGoogleOnlyAsync();
        var newEmail = NewEmail();
        var token = await UndoTokenAsync(newEmail);
        await AddPasswordAsync();
        using var changed = await PostAsync(
            "/api/v1/auth/change-password",
            new { currentPassword = AddedPassword, newPassword = "violet canyon whistle" });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        await AskToChangeEmailAsync(NewEmail(), "violet canyon whistle");
        using var forgot = await ForgotPasswordAsync(newEmail);
        await FromDatabaseAsync(database => database.Users.Where(u => u.Id == ActorId).ExecuteUpdateAsync(u => u
            .SetProperty(e => e.FailedSignInCount, 10)
            .SetProperty(e => e.LastFailedSignInAt, StoredNow())
            .SetProperty(e => e.SignInBlockedUntil, StoredNow().AddHours(1))));

        using var start = await StartUndoAsync(token);
        Assert.Equal(600, MaxAge(FlowCookie(start)));
        using var finish = await FinishUndoAsync(start, await UrlOfAsync(start));

        Assert.Equal($"{Page}?googleUndone=1", finish.Headers.Location!.AbsoluteUri);
        AssertFlowCleared(finish);
        Assert.Single(finish.Headers.GetValues("Set-Cookie"));
        var user = await FromDatabaseAsync(database => database.Users.AsNoTracking().SingleAsync(u => u.Id == ActorId));
        Assert.Equal((ActorUser.User.Email, null, null), (user.Email, user.PasswordHash, user.PasswordAddedAt));
        Assert.Equal((0, null, null), (user.FailedSignInCount, user.LastFailedSignInAt, user.SignInBlockedUntil));
        Assert.False(await FromDatabaseAsync(database => database.PasswordHistory.AnyAsync()));
        Assert.False(await FromDatabaseAsync(database => database.AuthTokens.AnyAsync()));
        Assert.Equal(SessionEndReason.EmailChangeUndone, (await SessionAsync(ActorUser.SessionId)).EndReason);
        Assert.False(await FromDatabaseAsync(database => database.Sessions.AnyAsync(s => s.EndedAt == null)));
        Assert.Equal(ActorId, Assert.Single(await LinksAsync()).UserId);
        var notice = await Brevo.AwaitEmailAsync(newEmail, "EmailChangeUndone");
        Assert.Contains("If this account had a password, it no longer works.", notice.Text, StringComparison.Ordinal);
        var logged = Assert.Single(LogsOf(AuthLog.Category, "EmailChangeUndone"));
        Assert.Equal(ActorId.ToString(), logged.GetStructuredStateValue("sub"));
        AssertNothingFromGoogleLogged();
    }

    [Fact]
    public async Task An_undo_with_google_removes_a_google_link_made_since_the_change()
    {
        await UseGoogleOnlyAsync();
        var token = await UndoTokenAsync(NewEmail());
        await FromDatabaseAsync(database => database.ExternalLogins
            .ExecuteUpdateAsync(l => l.SetProperty(e => e.LinkedAt, StoredNow().AddMinutes(1))));

        using var start = await StartUndoAsync(token);
        using var finish = await FinishUndoAsync(start, await UrlOfAsync(start));

        Assert.Equal($"{Page}?googleUndone=1", finish.Headers.Location!.AbsoluteUri);
        Assert.Empty(await LinksAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_wrong_kind_of_proof_is_an_invalid_link_and_counts_nothing(bool needsGoogle)
    {
        if (needsGoogle)
        {
            await UseGoogleOnlyAsync();
        }

        var token = await UndoTokenAsync(NewEmail(), needsGoogle ? null : TestUser.Password);
        if (needsGoogle)
        {
            await AddPasswordAsync();
        }

        using var refused = needsGoogle
            ? await SendAnonymousAsync(
                HttpMethod.Post,
                "/api/v1/auth/undo-email-change",
                new { token, recentPassword = "not my password", newPassword = "violet canyon whistle" })
            : await StartUndoAsync(token);

        await AssertInvalidTokenAsync(refused);
        Assert.Equal((0, 0), await TriesAsync());
        Assert.DoesNotContain(Logs(), log => log.Id.Name == "PasswordCheckFailed");
    }

    [Fact]
    public async Task An_undo_starts_only_for_a_live_link_to_a_free_address_past_the_csrf_check()
    {
        await UseGoogleOnlyAsync();
        var token = await UndoTokenAsync(NewEmail());
        using (var forged = await SendAnonymousAsync(HttpMethod.Post, Undo, new { token }))
        {
            Assert.Equal(ErrorCodes.CsrfRejected, Assert.Single(await forged.ReadErrors()).Code);
        }

        using (var unknown = await StartUndoAsync("not-a-real-token"))
        {
            await AssertInvalidTokenAsync(unknown);
        }

        Google.Unreachable = true;
        using (var offline = await StartUndoAsync(token))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, offline.StatusCode);
            AssertRefusedFor("googleUnavailable", ActorId);
        }

        await GiveOldEmailAwayAsync();
        using (var taken = await StartUndoAsync(token))
        {
            Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
            Assert.Equal(ErrorCodes.Duplicate, Assert.Single(await taken.ReadErrors()).Code);
            Assert.False(taken.Headers.Contains("Set-Cookie"));
        }

        Time.Advance(AuthToken.UndoLifetime);
        using var expired = await StartUndoAsync(token);
        await AssertInvalidTokenAsync(expired);
    }

    [Fact]
    public async Task A_failed_google_step_gives_the_link_back_and_uses_up_no_try()
    {
        await UseGoogleOnlyAsync();
        var token = await UndoTokenAsync(NewEmail());
        using var start = await StartUndoAsync(token);
        var url = await UrlOfAsync(start);
        var state = StateOf(url);
        var fragment = $"#token={token}&proof=google";

        using (var cancelled = await CallBackAsync(start, $"error=access_denied&state={state}"))
        {
            AssertFailed(cancelled, $"{Page}?googleError=cancelled{fragment}");
            AssertRefusedFor("cancelled", ActorId);
        }

        using (var wrongAccount = await FinishUndoAsync(start, url, "another-google-sub"))
        {
            AssertFailed(wrongAccount, $"{Page}?googleError=wrongAccount{fragment}");
        }

        using (var badCode = await CallBackAsync(start, $"code=made-up&state={state}"))
        {
            AssertFailed(badCode, $"{Page}?googleError=failed{fragment}");
        }

        Assert.Equal((0, 0), await TriesAsync());
        for (var request = 0; request < 17; request++)
        {
            using var _ = await GetAsBrowserAsync("start");
        }

        using var limited = await FinishUndoAsync(start, url);
        AssertFailed(limited, $"{Page}?googleError=tooManyRequests{fragment}");
    }

    [Fact]
    public async Task A_link_that_died_or_an_address_taken_during_the_trip_gives_no_link_back()
    {
        await UseGoogleOnlyAsync();
        var newEmail = NewEmail();
        var token = await UndoTokenAsync(newEmail);
        Time.Advance(AuthToken.UndoLifetime - TimeSpan.FromMinutes(5));
        using var start = await StartUndoAsync(token);
        var url = await UrlOfAsync(start);
        await GiveOldEmailAwayAsync();

        using (var taken = await FinishUndoAsync(start, url))
        {
            AssertFailed(taken, $"{Page}?googleError=emailTaken");
            AssertRefusedFor("oldEmailTaken", ActorId);
        }

        Time.Advance(TimeSpan.FromMinutes(5));
        using var expired = await FinishUndoAsync(start, url);

        AssertFailed(expired, $"{Page}?googleError=linkExpired");
        Assert.Equal(
            "undoLinkExpired", LogsOf(AuthLog.Category, "GoogleFlowFailed")[^1].GetStructuredStateValue("reason"));
        Assert.Equal(newEmail, await FromDatabaseAsync(database =>
            database.Users.Where(u => u.Id == ActorId).Select(u => u.Email).SingleAsync()));
    }

    private async Task<string> UndoTokenAsync(string newEmail, string? password = null)
    {
        await ConfirmEmailChangeAsync(await AskToChangeEmailAsync(newEmail, password));
        var notice = await Brevo.AwaitEmailAsync(ActorUser.User.Email, "EmailChanged");
        Assert.Equal(password is null, notice.Text.Contains("&proof=google", StringComparison.Ordinal));
        return notice.TokenFrom(AppRoutes.UndoEmailChange);
    }

    private Task<HttpResponseMessage> StartUndoAsync(string token) => SendFromBrowserAsync(Undo, new { token });

    private Task<HttpResponseMessage> FinishUndoAsync(HttpResponseMessage start, Uri url, string subject = Subject) =>
        CallBackAsync(start, $"code={Google.IssueCode(url, subject)}&state={StateOf(url)}");

    private async Task GiveOldEmailAwayAsync()
    {
        var other = await CreateUserAsync();
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == other.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(e => e.Email, ActorUser.User.Email)));
    }

    private Task<(int SignIn, int Undo)> TriesAsync() => FromDatabaseAsync(async database => (
        await database.Users.Where(u => u.Id == ActorId).Select(u => u.FailedSignInCount).SingleAsync(),
        await database.AuthTokens
            .Where(t => t.UserId == ActorId && t.Kind == AuthTokenKind.Undo)
            .Select(t => t.WrongPasswordCount)
            .SingleAsync()));

    private static async Task AssertInvalidTokenAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = Assert.Single(await response.ReadErrors());
        Assert.Equal(("token", ErrorCodes.InvalidToken), (error.Field, error.Code));
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    private async Task UseGoogleOnlyAsync()
    {
        await RemovePasswordAsync(ActorId);
        await LinkGoogleAsync(ActorId, Subject);
        Time.Advance(TimeSpan.FromMinutes(1));
    }

    private async Task<string> AskToChangeEmailAsync(string newEmail, string? password = null)
    {
        if (password is null)
        {
            await ConfirmWithGoogleAsync(ActorUser.SessionId);
        }

        using var asked = password is null
            ? await PostAsync("/api/v1/auth/change-email", new { newEmail, password })
            : await SendWithTokenAsync(
                HttpMethod.Post, "/api/v1/auth/change-email", await StartSessionAsync(ActorId), new { newEmail, password });
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        return (await AwaitEmailAsync(newEmail)).TokenFrom(AppRoutes.ConfirmEmailChange);
    }

    private async Task ConfirmEmailChangeAsync(string token)
    {
        using var confirmed = await SendAnonymousAsync(
            HttpMethod.Post, "/api/v1/auth/confirm-email-change", new { token });
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
    }

    private async Task AddPasswordAsync()
    {
        await ConfirmWithGoogleAsync(ActorUser.SessionId);
        using var added = await SendWithTokenAsync(
            HttpMethod.Post,
            "/api/v1/auth/add-password",
            await IssueTokenAsync(ActorUser),
            new { newPassword = AddedPassword },
            BrowserHeaders());
        Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
    }

    private async Task<HttpResponseMessage> UnlinkAsync() => await SendWithTokenAsync(
        HttpMethod.Post,
        "/api/v1/auth/google/unlink",
        await StartSessionAsync(ActorId),
        new { password = AddedPassword },
        BrowserHeaders());

    private async Task AssertUnlinkWaitsAsync(DateTime until)
    {
        using var refused = await UnlinkAsync();

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var body = await refused.ReadEnvelope<UndoNeedsGoogleDto>();
        Assert.Equal(ErrorCodes.UndoNeedsGoogle, Assert.Single(body.Errors!).Code);
        Assert.Equal(until, body.Data!.UnlinkableAt);
        Assert.Equal(until, await UnlinkableAtAsync());
    }

    private async Task<DateTime?> UnlinkableAtAsync()
    {
        using var profile = await SendWithTokenAsync(
            HttpMethod.Get, "/api/v1/profile", await StartSessionAsync(ActorId));
        return (await profile.ReadEnvelope<UserDto>()).Data!.GoogleUnlinkableAt;
    }

    private Task<(AuthTokenKind, bool?)> RememberedAsync() => FromDatabaseAsync(async database =>
    {
        var token = await database.AuthTokens.AsNoTracking().SingleAsync(t => t.UserId == ActorId);
        return (token.Kind, token.HadRecentPassword);
    });
}
