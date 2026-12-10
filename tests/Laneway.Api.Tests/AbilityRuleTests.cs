using System.Text.Json;
using Xunit;

namespace Laneway.Api.Tests;

public class AbilityRuleTests
{
    private static readonly Guid CallerId = Guid.Parse("7b0c2a5e-0000-4000-8000-000000000001");

    private static readonly string Author = $$"""{"createdBy":"{{CallerId}}"}""";
    private static readonly string Self = $$"""{"user.id":"{{CallerId}}"}""";
    private static readonly string NotAuthor = $$$"""{"createdBy":{"$ne":"{{{CallerId}}}"}}""";
    private static readonly string NotSelf = $$$"""{"user.id":{"$ne":"{{{CallerId}}}"}}""";
    private const string AdminRole = """{"role":"Admin"}""";

    private static readonly string ReadOnly = Refusals.ReadOnlyRole.Message;
    private static readonly string BoardAdmin = Refusals.RequiresBoardAdmin.Message;
    private static readonly string BoardMember = Refusals.RequiresBoardMember.Message;
    private static readonly string WorkspaceMember = Refusals.RequiresWorkspaceMember.Message;
    private static readonly string WorkspaceAdmin = Refusals.RequiresWorkspaceAdmin.Message;
    private const string AlreadyMember = "You're already on this board.";
    private const string Archived = "This board is archived.";

    [Fact]
    public void A_board_admin_may_do_everything_but_change_others_comments()
    {
        var rules = Board(Role.Admin, selfJoin: true);

        Assert.Equal(
        [
            "+ read,update,delete,move,archive Board",
            "+ create,read,update,delete,move,archive List,Card,Checklist",
            "+ create,read,update,delete Label,Attachment,BoardMember",
            "+ create,read,delete Comment",
            "+ read Activity",
            "+ read,delete Invite",
            "+ update BoardSettings",
            $"+ update Comment {Author}",
            $"+ delete BoardMember {Self}",
            $"- update Comment {NotAuthor} | {Refusals.NotAuthor.Message}",
            $"- join Board | {AlreadyMember}"
        ], rules);
    }

    [Fact]
    public void A_normal_member_edits_the_board_but_leaves_admin_work_to_admins()
    {
        var rules = Board(Role.Normal);

        Assert.Equal(
        [
            "+ read,update Board",
            "+ create,read,update,delete,move,archive List,Card,Checklist",
            "+ create,read,update,delete Label,Attachment",
            "+ create,read Comment",
            "+ read Activity,BoardMember",
            $"+ update,delete Comment {Author}",
            $"+ delete BoardMember {Self}",
            $"- update,delete Comment {NotAuthor} | {Refusals.NotAuthor.Message}",
            $"- delete,move,archive Board | {BoardAdmin}",
            $"- create,update BoardMember | {BoardAdmin}",
            $"- read,delete Invite | {BoardAdmin}",
            $"- update BoardSettings | {BoardAdmin}",
            $"- create BoardMember {AdminRole} | {BoardAdmin}",
            $"- delete BoardMember {NotSelf} | {BoardAdmin}",
            $"- join Board | {AlreadyMember}"
        ], rules);
    }

    [Fact]
    public void An_observer_reads_and_may_leave()
    {
        var rules = Board(Role.Observer);

        Assert.Equal(
        [
            "+ read Board,List,Card,Label,Checklist,Attachment,Comment,Activity,BoardMember",
            $"+ delete BoardMember {Self}",
            $"- update,delete,move,archive Board | {ReadOnly}",
            $"- create,update,delete,move,archive List,Card,Checklist | {ReadOnly}",
            $"- create,update,delete Label,Attachment,Comment | {ReadOnly}",
            $"- create,update BoardMember | {ReadOnly}",
            $"- read,delete Invite | {ReadOnly}",
            $"- update BoardSettings | {ReadOnly}",
            $"- create BoardMember {AdminRole} | {ReadOnly}",
            $"- delete BoardMember {NotSelf} | {ReadOnly}",
            $"- join Board | {AlreadyMember}"
        ], rules);
    }

    [Fact]
    public void A_reader_off_the_board_is_told_to_join_it()
    {
        var rules = Board(Role.None, member: false, workspaceMember: false);

        Assert.Equal(
        [
            "+ read Board,List,Card,Label,Checklist,Attachment,Comment,Activity,BoardMember",
            $"+ delete BoardMember {Self}",
            $"- update,delete,move,archive Board | {BoardMember}",
            $"- create,update,delete,move,archive List,Card,Checklist | {BoardMember}",
            $"- create,update,delete Label,Attachment,Comment | {BoardMember}",
            $"- create,update BoardMember | {BoardMember}",
            $"- read,delete Invite | {BoardMember}",
            $"- update BoardSettings | {BoardMember}",
            $"- create BoardMember {AdminRole} | {BoardMember}",
            $"- delete BoardMember {NotSelf} | {BoardMember}",
            $"- join Board | {BoardAdmin}"
        ], rules);
    }

    [Fact]
    public void Disabled_commenting_leaves_an_admin_only_deleting_comments()
    {
        var rules = Board(Role.Admin, commenting: BoardCommenting.Disabled);

        Assert.Contains("+ create,read,update,delete Label,Attachment,BoardMember", rules);
        Assert.Contains("+ read,delete Comment,Invite", rules);
        Assert.Contains($"- create,update Comment | {Refusals.CommentingDisabled.Message}", rules);
        Assert.DoesNotContain(rules, rule => rule.Contains("createdBy", StringComparison.Ordinal));
    }

    [Fact]
    public void Observers_commenting_lets_an_observer_comment_and_change_their_own()
    {
        var rules = Board(Role.Observer, commenting: BoardCommenting.Observers);

        Assert.Contains("+ create,read Comment", rules);
        Assert.Contains($"+ update,delete Comment {Author}", rules);
        Assert.Contains($"- update,delete Comment {NotAuthor} | {Refusals.NotAuthor.Message}", rules);
        Assert.Contains($"- create,update,delete Label,Attachment | {ReadOnly}", rules);
    }

    [Fact]
    public void Workspace_commenting_turns_on_who_is_in_the_workspace()
    {
        var reader = Board(Role.None, member: false, commenting: BoardCommenting.Workspace);
        var guest = Board(Role.Normal, workspaceMember: false, commenting: BoardCommenting.Workspace);
        var stranger = Board(Role.None, member: false, workspaceMember: false, commenting: BoardCommenting.Workspace);

        Assert.Contains("+ create,read Comment", reader);
        Assert.Contains($"+ update,delete Comment {Author}", reader);
        Assert.Contains("+ create,read Comment", guest);
        Assert.Contains($"- create,update,delete Comment | {WorkspaceMember}", stranger);
    }

    [Fact]
    public void Public_commenting_lets_any_reader_comment()
    {
        var rules = Board(Role.None, member: false, workspaceMember: false, commenting: BoardCommenting.Public);

        Assert.Contains("+ create,read Comment", rules);
        Assert.Contains($"+ update,delete Comment {Author}", rules);
    }

    [Fact]
    public void Members_adding_members_lets_a_normal_member_add_and_invite_but_never_grant_admin()
    {
        var rules = Board(Role.Normal, addingMembers: BoardAddingMembers.Members);

        Assert.Contains("+ create,read Comment,BoardMember", rules);
        Assert.Contains("+ read,delete Invite", rules);
        Assert.Contains($"- update BoardMember,BoardSettings | {BoardAdmin}", rules);
        Assert.Contains($"- create BoardMember {AdminRole} | {BoardAdmin}", rules);
    }

    [Fact]
    public void Self_join_lets_a_workspace_member_join_and_nobody_outside()
    {
        var reader = Board(Role.None, member: false, selfJoin: true);
        var stranger = Board(Role.None, member: false, workspaceMember: false, selfJoin: true);

        Assert.Contains("+ read,join Board", reader);
        Assert.Contains($"- join Board | {WorkspaceMember}", stranger);
    }

    [Theory]
    [InlineData(Role.Admin)]
    [InlineData(Role.Normal)]
    [InlineData(Role.Observer)]
    public void A_board_member_may_not_join_the_board_again(Role role)
    {
        var rules = Board(role, selfJoin: true);

        Assert.Equal(
            $"- join Board | {AlreadyMember}",
            Assert.Single(rules, rule => rule.Contains("join", StringComparison.Ordinal)));
    }

    [Fact]
    public void Self_join_turned_off_tells_a_workspace_member_to_ask_an_admin()
    {
        var rules = Board(Role.None, member: false);

        Assert.Contains($"- join Board | {BoardAdmin}", rules);
    }

    [Fact]
    public void An_archived_board_leaves_an_admin_archive_delete_and_member_removal()
    {
        var rules = Board(Role.Admin, selfJoin: true, archived: true);

        Assert.Equal(
        [
            "+ read,delete,archive Board",
            "+ read List,Card,Label,Checklist,Attachment,Comment,Activity,Invite",
            "+ read,delete BoardMember",
            $"+ delete BoardMember {Self}",
            "- create,update,delete,move List | The board this list is on is archived.",
            "- archive List | The board this list is on is archived. Restore the board first.",
            "- create,update,delete,move Card | The board this card is on is archived.",
            "- archive Card | The board this card is on is archived. Restore the board first.",
            "- create,update,delete,move Checklist | The board this checklist is on is archived.",
            "- archive Checklist | The board this checklist is on is archived. Restore the board first.",
            "- create,update,delete Label | The board this label is on is archived.",
            "- create,update,delete Attachment | The board this attachment is on is archived.",
            $"- update,move,join Board | {Archived}",
            $"- create,update BoardMember | {Archived}",
            $"- delete Invite | {Archived}",
            $"- update BoardSettings | {Archived}",
            "- create,update,delete Comment | The board this comment is on is archived."
        ], rules);
    }

    [Fact]
    public void An_archived_board_keeps_the_role_rules_on_archive_delete_and_member_removal_for_a_normal_member()
    {
        var rules = Board(Role.Normal, archived: true);

        Assert.Contains($"- delete,archive Board | {BoardAdmin}", rules);
        Assert.Contains($"- update,move,join Board | {Archived}", rules);
        Assert.Contains($"+ delete BoardMember {Self}", rules);
        Assert.Contains($"- delete BoardMember {NotSelf} | {BoardAdmin}", rules);
        Assert.Contains($"- create,update BoardMember | {Archived}", rules);
    }

    [Fact]
    public void A_workspace_admin_may_do_everything_in_the_workspace()
    {
        var rules = Workspace(Role.Admin);

        Assert.Equal(
        [
            "+ create,move Board",
            "+ read Activity",
            "+ read,delete Invite",
            "+ read,update,delete Workspace",
            "+ create,read,update,delete WorkspaceMember",
            $"+ delete WorkspaceMember {Self}"
        ], rules);
    }

    [Fact]
    public void A_normal_workspace_member_adds_boards_and_leaves_the_rest_to_admins()
    {
        var rules = Workspace(Role.Normal);

        Assert.Equal(
        [
            "+ create,move Board",
            "+ read Activity,Workspace,WorkspaceMember",
            $"+ delete WorkspaceMember {Self}",
            $"- read,delete Invite | {WorkspaceAdmin}",
            $"- update,delete Workspace | {WorkspaceAdmin}",
            $"- create,update WorkspaceMember | {WorkspaceAdmin}",
            $"- delete WorkspaceMember {NotSelf} | {WorkspaceAdmin}"
        ], rules);
    }

    [Fact]
    public void A_reader_off_the_workspace_reads_only_the_workspace()
    {
        var rules = Workspace(Role.None);

        Assert.Equal(
        [
            "+ read Workspace",
            $"+ delete WorkspaceMember {Self}",
            $"- create,move Board | {WorkspaceMember}",
            $"- read Activity,WorkspaceMember | {WorkspaceMember}",
            $"- read,delete Invite | {WorkspaceAdmin}",
            $"- update,delete Workspace | {WorkspaceAdmin}",
            $"- create,update WorkspaceMember | {WorkspaceAdmin}",
            $"- delete WorkspaceMember {NotSelf} | {WorkspaceAdmin}"
        ], rules);
    }

    private static List<string> Board(
        Role role,
        bool? member = null,
        bool workspaceMember = true,
        BoardCommenting commenting = BoardCommenting.Members,
        BoardAddingMembers addingMembers = BoardAddingMembers.Admins,
        bool selfJoin = false,
        bool archived = false)
    {
        var standing = new BoardStanding(
            role, member ?? role != Role.None, workspaceMember, commenting, addingMembers, selfJoin);
        return Lines(Abilities.ForBoard(standing, archived, CallerId));
    }

    private static List<string> Workspace(Role role) =>
        Lines(Abilities.ForWorkspace(new WorkspaceStanding(role), CallerId));

    private static List<string> Lines(AbilitiesDto abilities) =>
        abilities.Rules.Select(rule =>
            (rule.Inverted == true ? "- " : "+ ")
            + string.Join(",", rule.Action) + " " + string.Join(",", rule.Subject)
            + (rule.Conditions is { } conditions ? " " + JsonSerializer.Serialize(conditions) : "")
            + (rule.Reason is { } reason ? " | " + reason : "")).ToList();
}
