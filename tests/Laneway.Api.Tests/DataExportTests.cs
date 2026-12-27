using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public class DataExportTests : ApiTests
{
    private const string ExportPath = "/api/v1/data-export";

    private static readonly object ExportBody = new { password = TestUser.Password };

    public DataExportTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task The_export_streams_a_zip_of_the_users_data_and_completes_its_record()
    {
        var workspace = await CreateWorkspaceAsync("Team");
        var board = await CreateBoardAsync(workspace.Id, "Roadmap");
        var list = await CreateListAsync(board.Id, "Doing");
        var card = await CreateCardAsync(list.Id, "Write the brief");
        var label = await CreateLabelAsync(board.Id, "Urgent");
        await AddLabelAsync(card.Id, label.Id);
        var checklist = await CreateChecklistAsync(card.Id, "Steps");
        await CreateCheckItemAsync(checklist.Id, "Outline");
        await CreateCommentAsync(card.Id, "Draft is up");
        var other = await AddBoardMemberAsync(board.Id, BoardRole.Normal);
        await CreateCommentAsync(card.Id, "Looks good", other);
        var theirList = await CreateListAsync(board.Id, "Theirs");
        var theirCard = await CreateCardAsync(theirList.Id, "Their card");
        await FromDatabaseAsync(database => database.Cards.Where(c => c.Id == theirCard.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.CreatedBy, other.Id)));
        await CreateCommentAsync(theirCard.Id, "On their card");
        var kept = await SeedFileAsync(card.Id, "notes/../plan.txt", "The plan\n"u8.ToArray());
        var gone = await SeedFileAsync(card.Id, "lost.png", bytes: null);
        await SeedInviteAsync(workspace.Id, "jane.doe@example.org");

        using var response = await SendWithTokenAsync(
            HttpMethod.Post, ExportPath, ActorUser.AccessToken, ExportBody, BrowserHeaders());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(
            $"laneway-data-export-{StoredNow():yyyy-MM-dd}.zip",
            response.Content.Headers.ContentDisposition?.FileName);
        var zip = await ReadZipAsync(response);
        var filePath = $"files/{kept}-notes..plan.txt";
        Assert.Equal(
            [
                "README.txt", "account/memberships.json", "account/profile.json", "account/sessions.json",
                "account/terms-acceptances.json", "activity.json", "email/deliveries.json",
                "email/invites-received.json", "email/invites-sent.json", "email/suppression.json", filePath,
                "manifest.json", "work/attachments.json", "work/boards.json", "work/cards.json",
                "work/comments.json", "work/lists.json", "work/workspaces.json"
            ],
            zip.Keys.Order(StringComparer.Ordinal));
        Assert.All(zip.Values, bytes => Assert.False(bytes.AsSpan().StartsWith("\uFEFF"u8)));
        Assert.Equal("The plan\n"u8.ToArray(), zip[filePath]);

        using var profile = Json(zip, "account/profile.json");
        Assert.Equal(ActorUser.User.Email, profile.RootElement.GetProperty("email").GetString());
        Assert.True(profile.RootElement.GetProperty("passwordSet").GetBoolean());
        var everything = string.Concat(zip.Where(pair => pair.Key.EndsWith(".json", StringComparison.Ordinal))
            .Select(pair => Encoding.UTF8.GetString(pair.Value)));
        var hash = await FromDatabaseAsync(database =>
            database.Users.Where(u => u.Id == ActorId).Select(u => u.PasswordHash!).SingleAsync());
        Assert.DoesNotContain(hash, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(ActorId.ToString(), everything, StringComparison.Ordinal);
        Assert.DoesNotContain(other.Id.ToString(), everything, StringComparison.Ordinal);

        using var cards = Json(zip, "work/cards.json");
        var exported = Assert.Single(cards.RootElement.EnumerateArray());
        Assert.Equal(
            ("Write the brief", "Roadmap", "Team", "Urgent", "Steps", "Outline"),
            (exported.GetProperty("title").GetString(),
                exported.GetProperty("boardName").GetString(),
                exported.GetProperty("workspaceName").GetString(),
                exported.GetProperty("labels")[0].GetString(),
                exported.GetProperty("checklists")[0].GetProperty("name").GetString(),
                exported.GetProperty("checklists")[0].GetProperty("items")[0].GetProperty("name").GetString()));

        using var comments = Json(zip, "work/comments.json");
        Assert.Equal(
            [("Draft is up", "Write the brief", "You"), ("On their card", "Their card", "You")],
            comments.RootElement.EnumerateArray().Select(c => (
                c.GetProperty("text").GetString(),
                c.GetProperty("cardTitle").GetString(),
                c.GetProperty("author").GetString())).Order());

        using var activity = Json(zip, "activity.json");
        var added = Assert.Single(activity.RootElement.EnumerateArray(),
            entry => entry.GetProperty("type").GetString() == "AddMember");
        Assert.Equal(("You", "Member"), (
            added.GetProperty("actor").GetString(),
            added.GetProperty("data").GetProperty("member").GetString()![..6]));

        using var attachments = Json(zip, "work/attachments.json");
        var byId = attachments.RootElement.EnumerateArray().ToDictionary(a => a.GetProperty("id").GetGuid());
        Assert.Equal((filePath, false), (byId[kept].GetProperty("file").GetString(), byId[kept].GetProperty("missing").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, byId[gone].GetProperty("file").ValueKind);
        Assert.True(byId[gone].GetProperty("missing").GetBoolean());
        Assert.Contains(gone.ToString(), Encoding.UTF8.GetString(zip["README.txt"]), StringComparison.Ordinal);

        using var sent = Json(zip, "email/invites-sent.json");
        Assert.Equal("j***@example.org", Assert.Single(sent.RootElement.EnumerateArray()).GetProperty("invitee").GetString());

        using var manifest = Json(zip, "manifest.json");
        Assert.Equal(1, manifest.RootElement.GetProperty("formatVersion").GetInt32());
        Assert.Equal("2026-12-23", manifest.RootElement.GetProperty("privacyPolicyVersion").GetString());

        var record = await FromDatabaseAsync(database => database.ExportRecords.AsNoTracking().SingleAsync());
        Assert.Equal(
            (ActorId, StoredNow(), StoredNow(), 1, zip.Count),
            (record.UserId, record.StartedAt, record.CompletedAt, record.FormatVersion, record.FileCount));
        Assert.Equal(
            [ActorId],
            await FromDatabaseAsync(database => database.Deliveries
                .Where(d => d.Type == MessageType.DataDownloaded)
                .Select(d => d.UserId)
                .ToListAsync()));
    }

    [Fact]
    public async Task The_export_says_when_the_user_has_no_password()
    {
        await RemovePasswordAsync(ActorId);

        var contents = await FromDatabaseAsync(database =>
            new ExportReader(database).ReadAsync(ActorId, Random.Shared, CancellationToken.None));

        Assert.False(contents.Profile.PasswordSet);
    }

    [Fact]
    public async Task The_export_lists_the_users_google_link()
    {
        await LinkGoogleAsync(ActorId, "actor-sub");
        await LinkGoogleAsync((await CreateUserAsync()).Id, "other-sub");

        var contents = await FromDatabaseAsync(database =>
            new ExportReader(database).ReadAsync(ActorId, Random.Shared, CancellationToken.None));

        Assert.Equal(
            ("actor-sub", StoredNow()), (contents.Profile.GoogleAccountId, contents.Profile.GoogleLinkedAt));
    }

    [Fact]
    public async Task A_fourth_export_at_once_gets_503_with_retry_after_and_writes_no_record()
    {
        var slots = Services.GetRequiredService<ExportSlots>();
        var taken = Enumerable.Range(0, ExportSlots.Count).Select(_ => slots.TryTake()).ToList();

        using var refused = await SendWithTokenAsync(
            HttpMethod.Post, ExportPath, ActorUser.AccessToken, ExportBody, BrowserHeaders());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), refused.Headers.RetryAfter?.Delta);
        Assert.Equal(ErrorCodes.ExportsBusy, Assert.Single(await refused.ReadErrors()).Code);
        Assert.False(await FromDatabaseAsync(database => database.ExportRecords.AnyAsync()));
        taken[0]!.Dispose();
        using var accepted = await SendWithTokenAsync(
            HttpMethod.Post, ExportPath, ActorUser.AccessToken, ExportBody, BrowserHeaders());
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        taken.ForEach(slot => slot?.Dispose());
    }

    [Fact]
    public async Task A_sixth_start_in_a_day_gets_429_tooManyExports_and_writes_no_record()
    {
        await SeedRecordAsync(ActorId, StoredNow());
        Time.Advance(TimeSpan.FromHours(1));
        for (var i = 0; i < 4; i++)
        {
            await SeedRecordAsync(ActorId, StoredNow());
        }

        Time.Advance(TimeSpan.FromHours(2));

        using (var refused = await ExportAsync())
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
            Assert.Equal(TimeSpan.FromHours(21), refused.Headers.RetryAfter?.Delta);
            var error = Assert.Single(await refused.ReadErrors());
            Assert.Equal((null, ErrorCodes.TooManyExports), (error.Field, error.Code));
        }

        Assert.Equal(5, await RecordCountAsync());
        Time.Advance(TimeSpan.FromHours(21));
        using var accepted = await ExportAsync();
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task A_second_export_while_one_runs_gets_409_and_writes_no_record()
    {
        var running = Services.GetRequiredService<ExportSlots>().TryHold(ActorId);

        using (var refused = await ExportAsync())
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var error = Assert.Single(await refused.ReadErrors());
            Assert.Equal((null, ErrorCodes.ExportRunning), (error.Field, error.Code));
        }

        Assert.Equal(0, await RecordCountAsync());
        running!.Dispose();
        using var accepted = await ExportAsync();
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task The_status_gives_the_last_completed_download_and_the_starts_left()
    {
        Assert.Equal(new DataExportStatusDto(null, 5, null), await StatusAsync());

        var oldestStart = StoredNow();
        await SeedRecordAsync(ActorId, oldestStart);
        Time.Advance(TimeSpan.FromHours(1));
        await SeedRecordAsync(ActorId, StoredNow());
        var lastCompleted = StoredNow();
        Time.Advance(TimeSpan.FromHours(1));
        await SeedRecordAsync(ActorId, StoredNow(), completed: false);
        await SeedRecordAsync((await CreateUserAsync()).Id, StoredNow());

        Assert.Equal(new DataExportStatusDto(lastCompleted, 2, null), await StatusAsync());

        await SeedRecordAsync(ActorId, StoredNow(), completed: false);
        await SeedRecordAsync(ActorId, StoredNow(), completed: false);

        Assert.Equal(
            new DataExportStatusDto(lastCompleted, 0, oldestStart + ExportAllowance.Window), await StatusAsync());
    }

    [Fact]
    public async Task Export_records_go_after_a_year_and_at_the_purge()
    {
        var leaver = await CreateUserAsync();
        using (var leave = await PostAsync("/api/v1/auth/delete-user", new { password = TestUser.Password }, leaver))
        {
            Assert.Equal(HttpStatusCode.NoContent, leave.StatusCode);
        }

        await SeedRecordAsync(ActorId, StoredNow());
        await SeedRecordAsync(leaver.Id, StoredNow());
        Time.Advance(TimeSpan.FromDays(1));
        var later = await SeedRecordAsync(ActorId, StoredNow());
        Time.Advance(User.DeletionWindow);
        Assert.Equal(1, await Services.GetRequiredService<AccountPurger>().PurgeAsync(CancellationToken.None));
        Assert.Equal(2, await RecordCountAsync());
        Time.Advance(ExportRecordSweeper.KeptFor - User.DeletionWindow - TimeSpan.FromDays(1));
        Assert.Equal(1, await Services.GetRequiredService<ExportRecordSweeper>().SweepAsync(CancellationToken.None));

        Assert.Equal(
            [later],
            await FromDatabaseAsync(database => database.ExportRecords.Select(r => r.Id).ToListAsync()));
    }

    private async Task<HttpResponseMessage> ExportAsync() =>
        await SendWithTokenAsync(
            HttpMethod.Post, ExportPath, await IssueTokenAsync(ActorUser), ExportBody, BrowserHeaders());

    private Task<int> RecordCountAsync() => FromDatabaseAsync(database => database.ExportRecords.CountAsync());

    private async Task<DataExportStatusDto?> StatusAsync()
    {
        using var response = await SendWithTokenAsync(HttpMethod.Get, ExportPath, await IssueTokenAsync(ActorUser));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.ReadEnvelope<DataExportStatusDto>()).Data;
    }

    private async Task<Guid> SeedRecordAsync(Guid userId, DateTime startedAt, bool completed = true)
    {
        var id = Guid.NewGuid();
        await FromDatabaseAsync(database =>
        {
            database.ExportRecords.Add(new ExportRecord
            {
                Id = id,
                UserId = userId,
                StartedAt = startedAt,
                CompletedAt = completed ? startedAt : null,
                FormatVersion = 1,
                FileCount = completed ? 17 : null
            });
            return database.SaveChangesAsync();
        });
        return id;
    }

    private async Task<Guid> SeedFileAsync(Guid cardId, string fileName, byte[]? bytes)
    {
        var id = Guid.NewGuid();
        var key = AttachmentStorage.KeyFor(cardId, id);
        if (bytes is not null)
        {
            AttachmentFiles.Put(key, bytes);
        }

        await FromDatabaseAsync(database =>
        {
            database.Attachments.Add(new Attachment
            {
                Id = id,
                CardId = cardId,
                Kind = AttachmentKind.File,
                Name = fileName,
                FileName = fileName,
                MimeType = "text/plain",
                Bytes = bytes?.Length ?? 10,
                ObjectKey = key,
                CreatedAt = StoredNow(),
                CreatedBy = ActorId
            });
            return database.SaveChangesAsync();
        });
        return id;
    }

    private Task SeedInviteAsync(Guid workspaceId, string email) =>
        FromDatabaseAsync(database =>
        {
            database.Invites.Add(new Invite
            {
                Id = Guid.NewGuid(),
                WorkspaceId = workspaceId,
                Email = email,
                Role = "Normal",
                InvitedBy = ActorId,
                CreatedAt = StoredNow(),
                EmailedAt = StoredNow(),
                ExpiresAt = StoredNow() + Invites.Lifetime
            });
            return database.SaveChangesAsync();
        });

    private static async Task<Dictionary<string, byte[]>> ReadZipAsync(HttpResponseMessage response)
    {
        await using var archive = await ZipArchive.CreateAsync(
            new MemoryStream(await response.Content.ReadAsByteArrayAsync()), ZipArchiveMode.Read, false, null);
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            await using var stream = await entry.OpenAsync();
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            entries[entry.FullName] = copy.ToArray();
        }

        return entries;
    }

    private static JsonDocument Json(Dictionary<string, byte[]> zip, string path) => JsonDocument.Parse(zip[path]);
}
