using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleConfirmedActionTests : ApiTests
{
    public GoogleConfirmedActionTests(TestStack stack) : base(stack)
    {
    }

    public static TheoryData<string> Actions => ["change-email", "data-export", "delete-user"];

    [Theory]
    [MemberData(nameof(Actions))]
    [InlineData("add-password")]
    public async Task A_user_with_no_password_needs_a_live_confirmation_for_each_action(string action)
    {
        await RemovePasswordAsync(ActorId);

        using (var missing = await ActAsync(action))
        {
            await AssertNeedsConfirmationAsync(missing);
        }

        await ConfirmWithGoogleAsync(ActorUser.SessionId);
        Time.Advance(GoogleConfirmation.Lifetime);
        using (var stale = await ActAsync(action))
        {
            await AssertNeedsConfirmationAsync(stale);
        }

        var user = await FromDatabaseAsync(database => database.Users.AsNoTracking().SingleAsync(u => u.Id == ActorId));
        Assert.Equal((0, null), (user.FailedSignInCount, user.DeletionDate));
        Assert.False(await FromDatabaseAsync(database => database.Deliveries.AnyAsync()));

        await ConfirmWithGoogleAsync(ActorUser.SessionId);
        using (var confirmed = await ActAsync(action))
        {
            Assert.True(confirmed.IsSuccessStatusCode, $"{action} answered {confirmed.StatusCode}.");
        }

        Assert.False(await HasUnusedConfirmationAsync());
    }

    [Fact]
    public async Task A_user_with_a_password_cannot_use_a_confirmation_instead()
    {
        await ConfirmWithGoogleAsync(ActorUser.SessionId);

        foreach (var action in Actions.Select(row => row.Data))
        {
            using var response = await ActAsync(action);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = Assert.Single(await response.ReadErrors());
            Assert.Equal(("password", ErrorCodes.Required), (error.Field, error.Code));
        }

        Assert.True(await HasUnusedConfirmationAsync());
    }

    [Fact]
    public async Task A_refused_action_leaves_the_confirmation_for_the_next_try()
    {
        await RemovePasswordAsync(ActorId);
        await ConfirmWithGoogleAsync(ActorUser.SessionId);
        var workspace = await CreateWorkspaceAsync("Design");
        await AddWorkspaceMemberAsync(workspace.Id, WorkspaceRole.Normal);
        var other = await CreateUserAsync();

        using (var takenEmail = await ActAsync("change-email", other.User.Email))
        {
            await AssertConflictAsync(takenEmail, ErrorCodes.Duplicate);
        }

        using (var lastAdmin = await ActAsync("delete-user"))
        {
            await AssertConflictAsync(lastAdmin, ErrorCodes.LastAdmin);
        }

        using (Services.GetRequiredService<ExportSlots>().TryHold(ActorId))
        using (var running = await ActAsync("data-export"))
        {
            await AssertConflictAsync(running, ErrorCodes.ExportRunning);
        }

        using var export = await ActAsync("data-export");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
    }

    [Fact]
    public async Task Changing_the_email_with_a_confirmation_keeps_the_google_link()
    {
        await RemovePasswordAsync(ActorId);
        await LinkGoogleAsync(ActorId);
        await ConfirmWithGoogleAsync(ActorUser.SessionId);
        var newEmail = NewEmail();

        using var asked = await ActAsync("change-email", newEmail);
        var token = (await AwaitEmailAsync(newEmail)).TokenFrom(AppRoutes.ConfirmEmailChange);
        using var moved = await SendAnonymousAsync(HttpMethod.Post, "/api/v1/auth/confirm-email-change", new { token });

        Assert.Equal(HttpStatusCode.NoContent, moved.StatusCode);
        var (email, linked) = await FromDatabaseAsync(async database => (
            await database.Users.Where(u => u.Id == ActorId).Select(u => u.Email).SingleAsync(),
            await database.ExternalLogins.AnyAsync(l => l.UserId == ActorId)));
        Assert.Equal((newEmail, true), (email, linked));
    }

    [Fact]
    public async Task A_gated_user_with_no_password_can_export_and_the_email_names_google()
    {
        await RemovePasswordAsync(ActorId);
        await FromDatabaseAsync(database => database.TermsAcceptances.Where(a => a.UserId == ActorId).ExecuteDeleteAsync());
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == ActorId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, StoredNow() + User.DeletionWindow)));
        await ConfirmWithGoogleAsync(ActorUser.SessionId);

        using var export = await ActAsync("data-export");

        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var email = await Brevo.AwaitEmailAsync(ActorUser.User.Email, "DataDownloaded");
        Assert.Contains("secure your Google account", email.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_deletion_email_names_google_for_a_user_with_no_password_each_time_it_goes_out()
    {
        await RemovePasswordAsync(ActorId);
        await ConfirmWithGoogleAsync(ActorUser.SessionId);

        using var deleted = await ActAsync("delete-user");
        using var askedAgain = await SendAnonymousAsync(
            HttpMethod.Post, "/api/v1/auth/delete-request", new { email = ActorUser.User.Email });

        foreach (var nth in new[] { 1, 2 })
        {
            var email = await Brevo.AwaitEmailAsync(ActorUser.User.Email, "DeletionScheduled", nth);
            Assert.Contains("secure your Google account", email.Text, StringComparison.Ordinal);
        }
    }

    private async Task<HttpResponseMessage> ActAsync(string action, string? newEmail = null) =>
        await SendWithTokenAsync(
            HttpMethod.Post,
            action == "data-export" ? "/api/v1/data-export" : $"/api/v1/auth/{action}",
            await IssueTokenAsync(ActorUser),
            action switch
            {
                "change-email" => new { newEmail = newEmail ?? NewEmail() },
                "add-password" => new { newPassword = "quiet harbor lantern" },
                _ => new { }
            },
            BrowserHeaders());

    private Task<bool> HasUnusedConfirmationAsync() =>
        FromDatabaseAsync(database => database.Sessions.AnyAsync(s =>
            s.Id == ActorUser.SessionId && s.EndedAt == null && s.GoogleConfirmedAt != null));

    private static async Task AssertNeedsConfirmationAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = Assert.Single(await response.ReadErrors());
        Assert.Equal((null, ErrorCodes.RequiresGoogleConfirmation), (error.Field, error.Code));
    }

    private static async Task AssertConflictAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, Assert.Single(await response.ReadErrors()).Code);
    }
}
