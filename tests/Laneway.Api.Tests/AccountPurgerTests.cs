using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class AccountPurgerTests : ApiTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    public AccountPurgerTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task A_user_past_their_date_is_erased_and_their_shared_work_stays()
    {
        var shared = await CreateWorkspaceAsync("Shared");
        var board = await CreateBoardAsync(shared.Id, "Roadmap");
        var list = await CreateListAsync(board.Id, "Doing");
        var leaver = await AddWorkspaceMemberAsync(shared.Id, WorkspaceRole.Normal);
        var stayer = await AddWorkspaceMemberAsync(shared.Id, WorkspaceRole.Normal);
        using var joined = await PostAsync(BoardMembersPath(board.Id), new { userId = leaver.Id, role = "Normal" });
        Assert.Equal(HttpStatusCode.Created, joined.StatusCode);
        using var created = await PostAsync(CardsPath(list.Id), new { title = "Ship it", isDueComplete = false }, leaver);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var card = (await created.ReadEnvelope<CardDto>()).Data!;
        var comment = await CreateCommentAsync(card.Id, "Looks good", leaver);
        using var solo = await PostAsync("/api/v1/workspaces", new { name = "Solo", visibility = "Private" }, leaver);
        var soloId = (await solo.ReadEnvelope<WorkSpaceDto>()).Data!.Id;
        using var soloBoard = await PostAsync(BoardsPath(soloId), new { name = "Notes", visibility = "Workspace" }, leaver);
        Assert.Equal(HttpStatusCode.Created, soloBoard.StatusCode);
        await LinkGoogleAsync(leaver.Id, "leaver-sub");
        await LinkGoogleAsync(stayer.Id, "stayer-sub");
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == leaver.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(e => e.PasswordAddedAt, StoredNow())));
        await RequestDeletionAsync(leaver);
        await RequestDeletionAsync(stayer);
        using var cancel = await SendWithTokenAsync(
            HttpMethod.Post, "/api/v1/auth/cancel-deletion", await StartSessionAsync(stayer.Id));
        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);

        Time.Advance(User.DeletionWindow - Minute);
        Assert.Equal(0, await PurgeAsync());
        Time.Advance(2 * Minute);
        Assert.Equal(1, await PurgeAsync());

        var user = await FromDatabaseAsync(database =>
            database.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == leaver.Id));
        Assert.Equal(
            ("Deleted", "user", "", null, null, null, null, null, null),
            (user.FirstName, user.LastName, user.Email, user.PasswordHash, user.PhoneNumber, user.Bio,
                user.Location, user.ProfilePictureUrl, user.AgeConfirmedAt));
        Assert.Null(user.PasswordAddedAt);
        Assert.NotEqual(leaver.User.Username, user.Username);
        Assert.NotNull(user.DeletedAt);
        Assert.NotNull(user.PurgedAt);
        Assert.Equal(HttpStatusCode.NoContent, (await Brevo.AwaitLogDeleteAsync(leaver.User.Email)).Status);
        var left = await FromDatabaseAsync(async database => (
            await database.Accounts.IgnoreQueryFilters().CountAsync(a => a.UserId == leaver.Id),
            await database.WorkspaceMembers.CountAsync(m => m.UserId == leaver.Id),
            await database.BoardMembers.CountAsync(m => m.UserId == leaver.Id),
            await database.TermsAcceptances.CountAsync(a => a.UserId == leaver.Id),
            await database.WorkSpaces.AnyAsync(w => w.Id == soloId),
            await database.Boards.AnyAsync(b => b.WorkspaceId == soloId)));
        Assert.Equal((0, 0, 0, 0, false, false), left);
        Assert.Equal([stayer.Id], await FromDatabaseAsync(database =>
            database.ExternalLogins.Select(l => l.UserId).ToListAsync()));
        Assert.NotNull((await FromDatabaseAsync(database =>
            database.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == stayer.Id)))?.Id);

        Assert.Equal("Ship it", await FromDatabaseAsync(database =>
            database.Cards.Where(c => c.Id == card.Id).Select(c => c.Title).SingleAsync()));
        var named = await FromDatabaseAsync(database => database.ActivityEntries
            .Where(entry => entry.UserIds.Contains(leaver.Id))
            .Select(entry => entry.Data)
            .ToListAsync());
        Assert.Equal(6, named.Count);
        var text = string.Join('\n', named.Select(data => data.RootElement.GetRawText()));
        Assert.DoesNotContain(leaver.User.Username, text, StringComparison.Ordinal);
        var people = named
            .SelectMany(data => new[] { "actor", "member" }
                .Select(key => data.RootElement.TryGetProperty(key, out var person) ? person : default))
            .Where(person => person.ValueKind == JsonValueKind.Object)
            .Select(person => (
                person.GetProperty("id").GetString(),
                person.GetProperty("username").GetString(),
                person.GetProperty("firstName").GetString(),
                person.GetProperty("lastName").GetString()))
            .ToList();
        Assert.Contains(($"{ActorId}", ActorUser.User.Username, "Ana", "Waweru"), people);
        Assert.All(
            people.Where(person => person.Item1 == $"{leaver.Id}"),
            person => Assert.Equal(($"{leaver.Id}", "deleted-user", "Deleted", "user"), person));
        Assert.True(people.Count(person => person.Item1 == $"{leaver.Id}") >= named.Count);
        Assert.Equal("Looks good", await FromDatabaseAsync(database => database.ActivityEntries
            .Where(entry => entry.Id == comment.Id)
            .Select(entry => entry.Text)
            .SingleAsync()));

        using var again = await SignUpAsync(SignUpBody(leaver.User.Email, username: leaver.User.Username));
        Assert.True(again.IsSuccessStatusCode, $"Sign-up got {again.StatusCode}.");
        Assert.True(await FromDatabaseAsync(database =>
            database.Users.AnyAsync(u => u.Email == leaver.User.Email && u.Id != leaver.Id)));
    }

    [Fact]
    public async Task A_failed_purge_rolls_back_that_user_alone_and_retries_next_run()
    {
        var failing = await CreateUserAsync();
        var other = await CreateUserAsync();
        var date = StoredNow();
        await FromDatabaseAsync(database => database.Users
            .Where(u => u.Id == failing.Id || u.Id == other.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletionDate, date)));
        var refuse = $"""
            CREATE FUNCTION refuse_purge() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN RAISE EXCEPTION 'refused'; END $$;
            CREATE TRIGGER refuse_purge BEFORE DELETE ON "TermsAcceptances"
            FOR EACH ROW WHEN (OLD."UserId" = '{failing.Id}') EXECUTE FUNCTION refuse_purge();
            """;
        await FromDatabaseAsync(database => database.Database.ExecuteSqlRawAsync(refuse));
        Time.Advance(Minute);

        Assert.Equal(1, await PurgeAsync());

        var users = await FromDatabaseAsync(database => database.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == failing.Id || u.Id == other.Id)
            .ToDictionaryAsync(u => u.Id));
        Assert.Equal((failing.User.Email, (DateTime?)null), (users[failing.Id].Email, users[failing.Id].PurgedAt));
        Assert.NotNull(users[other.Id].PurgedAt);
        await Brevo.AwaitLogDeleteAsync(other.User.Email);
        Assert.DoesNotContain(failing.User.Email, Brevo.LogDeletes.Select(delete => delete.Address));
        Assert.False(await FromDatabaseAsync(database =>
            database.BrevoLogDeletes.AnyAsync(delete => delete.Address == failing.User.Email)));
        var failed = Assert.Single(LogsOf("Laneway.Api.AccountPurger", "PurgeFailed"));
        Assert.Equal(failing.Id.ToString(), failed.GetStructuredStateValue("UserId"));
        Assert.Empty(LogsOf("Laneway.Api.AccountPurger", "PurgeOverdue"));

        Time.Advance(AccountPurger.OverdueAfter);
        Assert.Equal(0, await PurgeAsync());
        var overdue = Assert.Single(LogsOf("Laneway.Api.AccountPurger", "PurgeOverdue"));
        Assert.Equal("1", overdue.GetStructuredStateValue("Overdue"));

        await FromDatabaseAsync(database => database.Database.ExecuteSqlRawAsync(
            """DROP TRIGGER refuse_purge ON "TermsAcceptances";"""));
        Assert.Equal(1, await PurgeAsync());
    }

    private Task<int> PurgeAsync() =>
        Services.GetRequiredService<AccountPurger>().PurgeAsync(CancellationToken.None);

    private async Task RequestDeletionAsync(TestUser user)
    {
        using var response = await PostAsync("/api/v1/auth/delete-user", new { password = TestUser.Password }, user);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}
