using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Laneway.Api.Tests;

public class DeleteRequestTests : ApiTests
{
    private static readonly TimeSpan Window = TimeSpan.FromDays(14);

    public DeleteRequestTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task The_emailed_link_shows_what_goes_and_confirming_it_starts_pending_deletion()
    {
        var solo = await CreateWorkspaceAsync("Solo");
        var shared = await CreateWorkspaceAsync("Shared");
        await AddWorkspaceMemberAsync(shared.Id, WorkspaceRole.Admin);
        var deletionDate = StoredNow() + Window;

        using var asked = await AskAsync(ActorUser.User.Email);

        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        var email = await AwaitEmailAsync(ActorUser.User.Email);
        Assert.Equal("Confirm you want to delete your Laneway account", email.Subject);
        Assert.Equal(["ConfirmDeletion"], email.Tags);
        var token = email.TokenFrom(AppRoutes.ConfirmDeletion);
        using var first = await PreviewAsync(token);
        using var second = await PreviewAsync(token);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var facts = (await second.ReadEnvelope<DeleteRequestDto>()).Data!;
        Assert.Equal((ActorUser.User.Email, deletionDate), (facts.Email, facts.DeletionDate));
        Assert.Equal([new DeletionPlaceDto(solo.Id, "Solo")], facts.SoleMemberWorkspaces);
        Assert.Empty(facts.SoleAdminWorkspaces);
        Assert.Empty(facts.SoleAdminBoards);

        using var confirmed = await ConfirmAsync(token);

        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.False(confirmed.Headers.Contains("Set-Cookie"));
        var user = await FromDatabaseAsync(database => database.Users.AsNoTracking().SingleAsync(u => u.Id == ActorId));
        Assert.Equal((deletionDate, (DateTime?)null), (user.DeletionDate, user.DeletedAt));
        using var profile = await GetAsync("/api/v1/profile");
        Assert.Equal(HttpStatusCode.Unauthorized, profile.StatusCode);
        var scheduled = await Brevo.AwaitEmailAsync(ActorUser.User.Email, "DeletionScheduled");
        Assert.Equal("Your Laneway account will be deleted", scheduled.Subject);
        var requested = Assert.Single(Logs(), log => log.Id.Name == "DeletionRequested");
        Assert.Null(requested.GetStructuredStateValue("sid"));
        using var reused = await ConfirmAsync(token);
        using var reread = await PreviewAsync(token);
        Assert.Equal(ErrorCodes.InvalidToken, Assert.Single(await reused.ReadErrors()).Code);
        Assert.Equal(ErrorCodes.InvalidToken, Assert.Single(await reread.ReadErrors()).Code);
    }

    [Fact]
    public async Task A_pending_user_gets_the_date_again_and_an_unknown_address_gets_nothing()
    {
        var deletionDate = StoredNow() + TimeSpan.FromDays(3);
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == ActorId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, deletionDate)));

        using var pending = await AskAsync(ActorUser.User.Email);
        using var unknown = await AskAsync(NewEmail());

        Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        Assert.Equal(await pending.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
        var email = await AwaitEmailAsync(ActorUser.User.Email);
        Assert.Equal(["DeletionScheduled"], email.Tags);
        Assert.DoesNotContain("#", email.Text, StringComparison.Ordinal);
        Assert.Equal(1, await FromDatabaseAsync(database => database.Deliveries.CountAsync()));
        Assert.False(await FromDatabaseAsync(database => database.AuthTokens.AnyAsync()));
        var skipped = Assert.Single(Logs(), log => log.Id.Name == "MessageSkipped");
        Assert.Equal("ConfirmDeletion", skipped.GetStructuredStateValue("messageType"));
        Assert.Equal("unknownAccount", skipped.GetStructuredStateValue("reason"));
    }

    [Fact]
    public async Task A_sole_admin_refusal_keeps_the_link_for_after_the_hand_off()
    {
        var workspace = await CreateWorkspaceAsync("Design");
        var member = await AddWorkspaceMemberAsync(workspace.Id, WorkspaceRole.Normal);
        using var asked = await AskAsync(ActorUser.User.Email);
        var token = (await AwaitEmailAsync(ActorUser.User.Email)).TokenFrom(AppRoutes.ConfirmDeletion);
        using var preview = await PreviewAsync(token);
        Assert.Equal(
            [new DeletionPlaceDto(workspace.Id, "Design")],
            (await preview.ReadEnvelope<DeleteRequestDto>()).Data!.SoleAdminWorkspaces);

        using var refused = await ConfirmAsync(token);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(ErrorCodes.LastAdmin, Assert.Single(await refused.ReadErrors()).Code);
        Assert.Null(await FromDatabaseAsync(database =>
            database.Users.Where(u => u.Id == ActorId).Select(u => u.DeletionDate).SingleAsync()));
        await FromDatabaseAsync(database => database.WorkspaceMembers
            .Where(m => m.WorkspaceId == workspace.Id && m.UserId == member.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Role, WorkspaceRole.Admin)));
        using var confirmed = await ConfirmAsync(token);
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
    }

    [Fact]
    public async Task A_link_older_than_an_hour_is_invalid()
    {
        using var asked = await AskAsync(ActorUser.User.Email);
        var token = (await AwaitEmailAsync(ActorUser.User.Email)).TokenFrom(AppRoutes.ConfirmDeletion);

        Time.Advance(TimeSpan.FromHours(1));

        using var preview = await PreviewAsync(token);
        using var confirm = await ConfirmAsync(token);
        Assert.Equal(HttpStatusCode.BadRequest, preview.StatusCode);
        Assert.Equal(ErrorCodes.InvalidToken, Assert.Single(await preview.ReadErrors()).Code);
        Assert.Equal(ErrorCodes.InvalidToken, Assert.Single(await confirm.ReadErrors()).Code);
        Assert.Null(await FromDatabaseAsync(database =>
            database.Users.Where(u => u.Id == ActorId).Select(u => u.DeletionDate).SingleAsync()));
    }

    [Fact]
    public async Task A_delete_request_counts_against_the_address_cap()
    {
        for (var ask = 0; ask < 5; ask++)
        {
            using var sent = await ForgotPasswordAsync(ActorUser.User.Email);
            await Brevo.AwaitSendsAsync(ask + 1);
        }

        using var capped = await AskAsync(ActorUser.User.Email);

        Assert.Equal(HttpStatusCode.Accepted, capped.StatusCode);
        Assert.False(await FromDatabaseAsync(database =>
            database.AuthTokens.AnyAsync(t => t.Kind == AuthTokenKind.DeleteRequest)));
        var skipped = Assert.Single(Logs(), log => log.Id.Name == "MessageSkipped");
        Assert.Equal(LogLevel.Warning, skipped.Level);
        Assert.Equal(("ConfirmDeletion", "addressCapped"), (
            skipped.GetStructuredStateValue("messageType"), skipped.GetStructuredStateValue("reason")));
    }

    private Task<HttpResponseMessage> AskAsync(string email) =>
        SendAnonymousAsync(HttpMethod.Post, "/api/v1/auth/delete-request", new { email });

    private Task<HttpResponseMessage> PreviewAsync(string token) =>
        SendAnonymousAsync(HttpMethod.Post, "/api/v1/auth/delete-request/preview", new { token });

    private Task<HttpResponseMessage> ConfirmAsync(string token) =>
        SendAnonymousAsync(HttpMethod.Post, "/api/v1/auth/delete-request/confirm", new { token });
}
