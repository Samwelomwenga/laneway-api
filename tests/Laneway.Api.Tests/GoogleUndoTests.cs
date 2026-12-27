using System.Net;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleUndoTests : GoogleFlowTests
{
    private const string AddedPassword = "quiet harbor lantern";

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
        var confirmToken = await AskToChangeEmailAsync(NewEmail());
        var changeExpiresAt = StoredNow() + AuthToken.ChangeEmailLifetime;
        await AddPasswordAsync();

        await AssertUnlinkWaitsAsync(changeExpiresAt);
        await ConfirmEmailChangeAsync(confirmToken);
        await AssertUnlinkWaitsAsync(StoredNow() + AuthToken.UndoLifetime);
        Assert.Single(await LinksAsync());

        Time.Advance(AuthToken.UndoLifetime);
        using var unlinked = await UnlinkAsync();

        Assert.Equal(HttpStatusCode.NoContent, unlinked.StatusCode);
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

        using var asked = await PostAsync("/api/v1/auth/change-email", new { newEmail, password });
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
    }

    private Task<(AuthTokenKind, bool?)> RememberedAsync() => FromDatabaseAsync(async database =>
    {
        var token = await database.AuthTokens.AsNoTracking().SingleAsync(t => t.UserId == ActorId);
        return (token.Kind, token.HadRecentPassword);
    });
}
