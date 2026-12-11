using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Laneway.Api.Tests;

[Collection(ApiCollection.Name)]
public class AbilitiesTests : AccessMatrix
{
    public AbilitiesTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task A_caller_who_cant_read_the_board_gets_the_read_routes_404()
    {
        var place = await SeedPlaceAsync(WorkspaceVisibility.Private, BoardVisibility.Private);
        var stranger = (await CallersAsync())[Caller.Stranger];

        using var abilities = await GetAsync($"/api/v1/boards/{place.BoardId}/abilities", stranger);
        using var board = await GetAsync($"/api/v1/boards/{place.BoardId}", stranger);

        Assert.Equal(HttpStatusCode.NotFound, abilities.StatusCode);
        Assert.Equal((await board.ReadEnvelope<object>()).Message, (await abilities.ReadEnvelope<object>()).Message);
    }

    [Fact]
    public async Task A_caller_who_cant_read_the_workspace_gets_the_read_routes_404()
    {
        var place = await SeedPlaceAsync(WorkspaceVisibility.Private, BoardVisibility.Private);
        var stranger = (await CallersAsync())[Caller.Stranger];

        using var abilities = await GetAsync($"/api/v1/workspaces/{place.WorkspaceId}/abilities", stranger);
        using var workspace = await GetAsync($"/api/v1/workspaces/{place.WorkspaceId}", stranger);

        Assert.Equal(HttpStatusCode.NotFound, abilities.StatusCode);
        Assert.Equal((await workspace.ReadEnvelope<object>()).Message, (await abilities.ReadEnvelope<object>()).Message);
    }

    [Fact]
    public async Task Board_abilities_send_the_role_and_raw_casl_rules()
    {
        var place = await SeedPlaceAsync(WorkspaceVisibility.Private, BoardVisibility.Workspace);
        var normal = (await CallersAsync())[Caller.BoardNormal];

        var data = await AbilitiesAsync($"/api/v1/boards/{place.BoardId}/abilities", normal);

        Assert.Equal("Normal", data.GetProperty("role").GetString());
        var rules = data.GetProperty("rules").EnumerateArray().ToList();
        var allowed = rules[0];
        Assert.Equal(["action", "subject"], allowed.EnumerateObject().Select(field => field.Name));
        var own = Assert.Single(rules, rule => rule.Has("conditions")
            && rule.GetProperty("conditions").Has("createdBy")
            && rule.GetProperty("conditions").GetProperty("createdBy").ValueKind == JsonValueKind.String);
        Assert.Equal(normal.Id, own.GetProperty("conditions").GetProperty("createdBy").GetGuid());
        var inverted = rules.Last();
        Assert.True(inverted.GetProperty("inverted").GetBoolean());
        Assert.False(string.IsNullOrEmpty(inverted.GetProperty("reason").GetString()));
    }

    [Fact]
    public async Task Board_abilities_send_the_effective_role()
    {
        var place = await SeedPlaceAsync(WorkspaceVisibility.Private, BoardVisibility.Workspace);
        var callers = await CallersAsync();
        var path = $"/api/v1/boards/{place.BoardId}/abilities";

        foreach (var (caller, role) in new[]
                 {
                     (Caller.BoardAdmin, "Admin"),
                     (Caller.BoardObserver, "Observer"),
                     (Caller.WorkspaceAdmin, "Admin"),
                     (Caller.WorkspaceNormal, "None")
                 })
        {
            var data = await AbilitiesAsync(path, callers[caller]);
            Assert.True(role == data.GetProperty("role").GetString(), caller.ToString());
        }
    }

    [Fact]
    public async Task Each_inverted_reason_is_the_message_the_write_route_refuses_with()
    {
        var place = await SeedPlaceAsync(WorkspaceVisibility.Private, BoardVisibility.Workspace);
        var callers = await CallersAsync();
        var observer = callers[Caller.BoardObserver];
        var normal = callers[Caller.BoardNormal];
        var workspaceNormal = callers[Caller.WorkspaceNormal];

        await AssertReasonAsync(
            $"/api/v1/boards/{place.BoardId}/abilities", observer, "delete", "List",
            () => DeleteAsync($"/api/v1/lists/{place.Content.ListId}", observer));
        await AssertReasonAsync(
            $"/api/v1/boards/{place.BoardId}/abilities", normal, "delete", "Board",
            () => DeleteAsync($"/api/v1/boards/{place.BoardId}", normal));
        await AssertReasonAsync(
            $"/api/v1/boards/{place.BoardId}/abilities", normal, "read", "Invite",
            () => GetAsync($"/api/v1/boards/{place.BoardId}/invites", normal));
        await AssertReasonAsync(
            $"/api/v1/workspaces/{place.WorkspaceId}/abilities", workspaceNormal, "delete", "Workspace",
            () => DeleteAsync($"/api/v1/workspaces/{place.WorkspaceId}", workspaceNormal));
    }

    [Fact]
    public async Task The_commenting_reason_is_the_message_posting_a_comment_refuses_with()
    {
        var place = await SeedPlaceAsync(WorkspaceVisibility.Private, BoardVisibility.Workspace);
        await FromDatabaseAsync(database => database.Boards
            .Where(board => board.Id == place.BoardId)
            .ExecuteUpdateAsync(board => board.SetProperty(found => found.Commenting, BoardCommenting.Disabled)));
        var admin = (await CallersAsync())[Caller.BoardAdmin];

        await AssertReasonAsync(
            $"/api/v1/boards/{place.BoardId}/abilities", admin, "create", "Comment",
            () => PostAsync($"/api/v1/cards/{place.Content.CardId}/comments", new { text = "Hello" }, admin));
    }

    [Fact]
    public async Task An_archived_board_allows_an_admin_only_archive_delete_and_member_removal()
    {
        var place = await SeedPlaceAsync(WorkspaceVisibility.Private, BoardVisibility.Workspace, archived: true);
        var admin = (await CallersAsync())[Caller.BoardAdmin];

        var rules = Rules(await AbilitiesAsync($"/api/v1/boards/{place.BoardId}/abilities", admin));

        var board = Assert.Single(rules, rule => !rule.Inverted && rule.Subjects.Contains("Board"));
        Assert.Equal(["read", "delete", "archive"], board.Actions);
        Assert.Contains(rules, rule => !rule.Inverted && rule.Conditions is null
            && rule.Subjects.SequenceEqual(["BoardMember"]) && rule.Actions.Contains("delete"));
        Assert.All(rules.Where(rule => !rule.Inverted).SelectMany(rule => rule.Actions),
            action => Assert.Contains(action, new[] { "read", "delete", "archive" }));
    }

    [Fact]
    public async Task Each_archived_reason_is_the_message_its_write_route_refuses_with()
    {
        var place = await SeedPlaceAsync(WorkspaceVisibility.Private, BoardVisibility.Workspace, archived: true);
        var callers = await CallersAsync();
        var admin = callers[Caller.BoardAdmin];
        var path = $"/api/v1/boards/{place.BoardId}/abilities";
        var content = place.Content;

        foreach (var (action, subject, write) in new (string, string, Func<Task<HttpResponseMessage>>)[]
                 {
                     ("update", "Board", () => PutAsync($"/api/v1/boards/{place.BoardId}", new { name = "Renamed" }, admin)),
                     ("update", "BoardSettings", () => PutAsync($"/api/v1/boards/{place.BoardId}/settings", new
                     {
                         commenting = "Members", addingMembers = "Admins", selfJoin = false, visibility = "Workspace"
                     }, admin)),
                     ("move", "Board", () => PutAsync(
                         $"/api/v1/boards/{place.BoardId}/workspace", new { workspaceId = place.WorkspaceId }, admin)),
                     ("update", "List", () => PutAsync($"/api/v1/lists/{content.ListId}", new { name = "Renamed" }, admin)),
                     ("archive", "List", () => PutAsync($"/api/v1/lists/{content.ListId}/archived", new { value = true }, admin)),
                     ("delete", "List", () => DeleteAsync($"/api/v1/lists/{content.ArchivedListId}", admin)),
                     ("delete", "Card", () => DeleteAsync($"/api/v1/cards/{content.ArchivedCardId}", admin)),
                     ("update", "Card", () => PutAsync(
                         $"/api/v1/cards/{content.CardId}", new { title = "Renamed", isDueComplete = false }, admin)),
                     ("update", "Label", () => PutAsync($"/api/v1/labels/{content.LabelId}", new { name = "Renamed" }, admin)),
                     ("update", "Attachment", () => PutAsync(
                         $"/api/v1/attachments/{content.AttachmentId}", new { name = "Renamed" }, admin)),
                     ("update", "Checklist", () => PutAsync(
                         $"/api/v1/checklists/{content.ChecklistId}", new { name = "Renamed" }, admin)),
                     ("update", "Comment", () => PutAsync(
                         $"/api/v1/comments/{content.CommentIds[admin.Id]}", new { text = "Edited." }, admin)),
                     ("create", "BoardMember", () => PostAsync(
                         $"/api/v1/boards/{place.BoardId}/members", new { userId = callers[Caller.WorkspaceNormal].Id }, admin)),
                     ("update", "BoardMember", () => PutAsync(
                         $"/api/v1/boards/{place.BoardId}/members/{callers[Caller.BoardNormal].Id}", new { role = "Observer" }, admin))
                 })
        {
            await AssertReasonAsync(path, admin, action, subject, write, HttpStatusCode.Conflict);
        }
    }

    [Fact]
    public async Task Workspace_abilities_send_the_workspace_role_or_none()
    {
        var place = await SeedPlaceAsync(WorkspaceVisibility.Public, BoardVisibility.Private);
        var callers = await CallersAsync();
        var path = $"/api/v1/workspaces/{place.WorkspaceId}/abilities";

        var admin = await AbilitiesAsync(path, callers[Caller.WorkspaceAdmin]);
        var stranger = await AbilitiesAsync(path, callers[Caller.Stranger]);

        Assert.Equal("Admin", admin.GetProperty("role").GetString());
        Assert.Equal("None", stranger.GetProperty("role").GetString());
        Assert.Contains(Rules(admin), rule => !rule.Inverted && rule.Subjects.Contains("Board") && rule.Actions.Contains("create"));
        Assert.Contains(Rules(stranger), rule => rule.Inverted && rule.Subjects.Contains("Board") && rule.Actions.Contains("create"));
    }

    private async Task AssertReasonAsync(
        string path,
        TestUser caller,
        string action,
        string subject,
        Func<Task<HttpResponseMessage>> write,
        HttpStatusCode refusedWith = HttpStatusCode.Forbidden)
    {
        var rules = Rules(await AbilitiesAsync(path, caller));
        var rule = Assert.Single(rules, rule => rule.Inverted && rule.Conditions is null
            && rule.Actions.Contains(action) && rule.Subjects.Contains(subject));

        using var refused = await write();

        Assert.True(refusedWith == refused.StatusCode, $"{action} {subject}: {refused.StatusCode}");
        Assert.Equal(Assert.Single(await refused.ReadErrors()).Message, rule.Reason);
    }

    private async Task<JsonElement> AbilitiesAsync(string path, TestUser caller)
    {
        using var response = await GetAsync(path, caller);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        return JsonDocument.Parse(body).RootElement.GetProperty("data").Clone();
    }

    private static List<RuleReply> Rules(JsonElement data) =>
        data.GetProperty("rules").EnumerateArray().Select(rule => new RuleReply(
            rule.GetProperty("action").EnumerateArray().Select(item => item.GetString()!).ToList(),
            rule.GetProperty("subject").EnumerateArray().Select(item => item.GetString()!).ToList(),
            rule.Has("conditions") ? rule.GetProperty("conditions").GetRawText() : null,
            rule.Has("inverted") && rule.GetProperty("inverted").GetBoolean(),
            rule.Has("reason") ? rule.GetProperty("reason").GetString() : null)).ToList();

    private sealed record RuleReply(
        List<string> Actions, List<string> Subjects, string? Conditions, bool Inverted, string? Reason);
}
