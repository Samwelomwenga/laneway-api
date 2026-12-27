using System.Net;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Laneway.Api.Tests;

public class PendingDeletionTests : ApiTests
{
    private static readonly TimeSpan Window = TimeSpan.FromDays(14);

    public PendingDeletionTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Asking_to_be_deleted_starts_a_14_day_window_that_cancel_ends()
    {
        var workspace = await CreateWorkspaceAsync("Design");
        var leaver = await AddWorkspaceMemberAsync(workspace.Id, WorkspaceRole.Admin);
        await FromDatabaseAsync(database =>
        {
            database.AuthTokens.Add(AuthToken.Issue(
                leaver.Id, AuthTokenKind.ChangeEmail, AuthToken.ChangeEmailLifetime, StoredNow(), NewEmail()).Row);
            return database.SaveChangesAsync();
        });
        var deletionDate = StoredNow() + Window;

        using var left = await RequestDeletionAsync(leaver);

        Assert.Equal(HttpStatusCode.NoContent, left.StatusCode);
        var user = await UserAsync(leaver.Id);
        Assert.Equal((deletionDate, (DateTime?)null), (user.DeletionDate, user.DeletedAt));
        Assert.False(await FromDatabaseAsync(database => database.AuthTokens.AnyAsync(t => t.UserId == leaver.Id)));
        var email = await AwaitEmailAsync(leaver.User.Email);
        Assert.Equal("Your Laneway account will be deleted", email.Subject);
        Assert.Contains($"{ApiFactory.AllowedOrigin}/sign-in", email.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("#", email.Text, StringComparison.Ordinal);

        using var members = await GetAsync(WorkspaceMembersPath(workspace.Id));
        Assert.Equal(
            [(ActorId, false), (leaver.Id, true)],
            (await members.ReadPage<WorkspaceMemberDto>()).Entries.Select(m => (m.User.Id, m.User.PendingDeletion)));
        using var soleAdmin = await RequestDeletionAsync(ActorUser);
        Assert.Equal(HttpStatusCode.Conflict, soleAdmin.StatusCode);
        Assert.Equal(ErrorCodes.LastAdmin, Assert.Single(await soleAdmin.ReadErrors()).Code);

        var session = await StartSessionAsync(leaver.Id);
        using var profile = await SendWithTokenAsync(HttpMethod.Get, "/api/v1/profile", session);
        Assert.Equal(deletionDate, (await profile.ReadEnvelope<UserDto>()).Data!.DeletionDate);
        using var cancel = await SendWithTokenAsync(HttpMethod.Post, "/api/v1/auth/cancel-deletion", session);
        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
        Assert.Null((await UserAsync(leaver.Id)).DeletionDate);
        using var workspaces = await SendWithTokenAsync(HttpMethod.Get, "/api/v1/workspaces", session);
        Assert.Equal(HttpStatusCode.OK, workspaces.StatusCode);
        Assert.Single(Logs(), log => log.Id.Name == "DeletionCancelled");
    }

    [Fact]
    public async Task Only_the_allow_list_takes_a_request_from_a_pending_user()
    {
        var deletionDate = StoredNow() + Window;
        var routes = SignedInRoute.All(Services);
        var passed = new List<string>();
        await foreach (var (route, userId) in WithinPasswordCheckLimitAsync(
            routes.Where(route => route.Template != "/api/v1/auth/cancel-deletion"),
            userId => FromDatabaseAsync(database => database.Users
                .Where(u => u.Id == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, deletionDate)))))
        {
            using var response = await SendWithTokenAsync(
                route.HttpMethod, route.Filled(), await StartSessionAsync(userId), headers: BrowserHeaders());
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            if (response.StatusCode != HttpStatusCode.Forbidden)
            {
                passed.Add(route.ToString());
                continue;
            }

            var envelope = await response.ReadEnvelope<PendingDeletionDto>();
            Assert.Equal(ErrorCodes.PendingDeletion, Assert.Single(envelope.Errors!).Code);
            Assert.Equal(deletionDate, envelope.Data!.DeletionDate);
        }

        Assert.True(routes.Count > 50, $"Only {routes.Count} routes were found.");
        Assert.Equal(
            [
                "GET /api/v1/data-export",
                "GET /api/v1/profile",
                "POST /api/v1/auth/google/confirm",
                "POST /api/v1/auth/sign-out",
                "POST /api/v1/auth/sign-out-everywhere",
                "POST /api/v1/data-export"
            ],
            passed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_pending_users_session_does_not_block_public_routes()
    {
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == ActorId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, StoredNow() + Window)));

        using var usedLink = await SendWithTokenAsync(
            HttpMethod.Post,
            "/api/v1/auth/delete-request/preview",
            await StartSessionAsync(ActorId),
            new { token = "used" });

        Assert.Equal(HttpStatusCode.BadRequest, usedLink.StatusCode);
        Assert.Equal(ErrorCodes.InvalidToken, Assert.Single(await usedLink.ReadErrors()).Code);
    }

    private Task<HttpResponseMessage> RequestDeletionAsync(TestUser user) =>
        PostAsync("/api/v1/auth/delete-user", new { password = TestUser.Password }, user);

    private Task<User> UserAsync(Guid id) =>
        FromDatabaseAsync(database => database.Users.AsNoTracking().SingleAsync(u => u.Id == id));
}
