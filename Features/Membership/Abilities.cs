using System.Text.Json;

namespace Laneway.Api;

public static class Abilities
{
    private const string Create = "create";
    private const string Read = "read";
    private const string Update = "update";
    private const string Delete = "delete";
    private const string Move = "move";
    private const string Archive = "archive";
    private const string Join = "join";

    private const string Board = "Board";
    private const string List = "List";
    private const string Card = "Card";
    private const string Label = "Label";
    private const string Checklist = "Checklist";
    private const string Attachment = "Attachment";
    private const string Comment = "Comment";
    private const string Activity = "Activity";
    private const string BoardMember = "BoardMember";
    private const string Invite = "Invite";
    private const string Workspace = "Workspace";
    private const string WorkspaceMember = "WorkspaceMember";
    private const string BoardSettings = "BoardSettings";

    private static readonly string[] Actions = [Create, Read, Update, Delete, Move, Archive, Join];

    private static readonly string[] Subjects =
    [
        Board, List, Card, Label, Checklist, Attachment, Comment, Activity, BoardMember, Invite, Workspace,
        WorkspaceMember, BoardSettings
    ];

    public static AbilitiesDto ForBoard(BoardStanding standing, bool archived, Guid callerId)
    {
        ArgumentNullException.ThrowIfNull(standing);

        var grants = new Grants();
        grants.Allow([Read], [Board, List, Card, Label, Checklist, Attachment, Comment, Activity, BoardMember]);

        var edit = BoardRules.Refusal(standing, BoardAction.Edit);
        grants.Add([Create, Update, Archive, Move, Delete], [List, Card, Checklist], edit);
        grants.Add([Create, Update, Delete], [Label, Attachment], edit);
        grants.Add([Update], [Board], edit);

        grants.Add([Create], [Comment], BoardRules.Refusal(standing, BoardAction.Comment));
        AddCommentChange(grants, standing, BoardAction.EditComment, Update, callerId);
        AddCommentChange(grants, standing, BoardAction.DeleteComment, Delete, callerId);

        grants.Add([Create], [BoardMember], BoardRules.Refusal(standing, BoardAction.AddMember));
        if (BoardRules.Refusal(standing, BoardAction.GrantAdmin) is { } grantAdmin)
        {
            grants.Add([Create], [BoardMember], grantAdmin, RoleIs(nameof(BoardRole.Admin)));
        }

        var administer = BoardRules.Refusal(standing, BoardAction.Administer);
        grants.Add([Update], [BoardMember], administer);
        grants.Add([Delete], [BoardMember], administer, administer is null ? null : UserIsNot(callerId));
        grants.Add([Update], [BoardSettings], administer);
        grants.Add([Archive, Delete, Move], [Board], administer);

        grants.Add([Delete], [BoardMember], BoardRules.Refusal(standing, BoardAction.Leave), UserIs(callerId));
        grants.Add([Read, Delete], [Invite], BoardRules.Refusal(standing, BoardAction.ManageInvites));
        grants.Add([Join], [Board], BoardRules.Refusal(standing, BoardAction.SelfJoin));

        return new AbilitiesDto(standing.Role, (archived ? grants.OnArchivedBoard() : grants).Rules());
    }

    public static AbilitiesDto ForWorkspace(WorkspaceStanding standing, Guid callerId)
    {
        ArgumentNullException.ThrowIfNull(standing);

        var grants = new Grants();
        grants.Allow([Read], [Workspace]);
        grants.Add([Read], [WorkspaceMember], WorkspaceRules.Refusal(standing, WorkspaceAction.ListMembers));
        grants.Add([Read], [Activity], WorkspaceRules.Refusal(standing, WorkspaceAction.ReadActivity));
        grants.Add([Create], [Board], WorkspaceRules.Refusal(standing, WorkspaceAction.CreateBoard));
        grants.Add([Move], [Board], WorkspaceRules.Refusal(standing, WorkspaceAction.MoveBoardIn));

        var administer = WorkspaceRules.Refusal(standing, WorkspaceAction.Administer);
        grants.Add([Update, Delete], [Workspace], administer);
        grants.Add([Create, Update], [WorkspaceMember], administer);
        grants.Add([Delete], [WorkspaceMember], administer, administer is null ? null : UserIsNot(callerId));

        grants.Add([Read, Delete], [Invite], WorkspaceRules.Refusal(standing, WorkspaceAction.ManageInvites));
        grants.Add([Delete], [WorkspaceMember], WorkspaceRules.Refusal(standing, WorkspaceAction.Leave), UserIs(callerId));

        return new AbilitiesDto(standing.Role, grants.Rules());
    }

    private static void AddCommentChange(
        Grants grants, BoardStanding standing, BoardAction action, string verb, Guid callerId)
    {
        var onOwn = BoardRules.CommentRefusal(standing, action, authored: true);
        var onOthers = BoardRules.CommentRefusal(standing, action, authored: false);
        if (onOthers is null)
        {
            grants.Allow([verb], [Comment]);
        }
        else if (onOwn is null)
        {
            grants.Allow([verb], [Comment], new Dictionary<string, object> { ["createdBy"] = callerId });
            grants.Add([verb], [Comment], onOthers, new Dictionary<string, object>
            {
                ["createdBy"] = new Dictionary<string, object> { ["$ne"] = callerId }
            });
        }
        else
        {
            grants.Add([verb], [Comment], onOwn);
        }
    }

    private static Dictionary<string, object> RoleIs(string role) => new() { ["role"] = role };

    private static Dictionary<string, object> UserIs(Guid userId) => new() { ["user.id"] = userId };

    private static Dictionary<string, object> UserIsNot(Guid userId) =>
        new() { ["user.id"] = new Dictionary<string, object> { ["$ne"] = userId } };

    private sealed record Grant(string Action, string Subject, Refusal? Refusal, Dictionary<string, object>? Conditions);

    private sealed class Grants
    {
        private readonly List<Grant> _grants = [];

        public void Allow(string[] actions, string[] subjects, Dictionary<string, object>? conditions = null) =>
            Add(actions, subjects, null, conditions);

        public void Add(
            string[] actions, string[] subjects, Refusal? refusal, Dictionary<string, object>? conditions = null)
        {
            foreach (var subject in subjects)
            {
                foreach (var action in actions)
                {
                    _grants.Add(new Grant(action, subject, refusal, conditions));
                }
            }
        }

        public Grants OnArchivedBoard()
        {
            var archived = new Grants();
            foreach (var grant in _grants)
            {
                var keeps = grant.Action == Read
                    || (grant.Subject == Board && grant.Action is Archive or Delete)
                    || (grant.Subject == BoardMember && grant.Action == Delete);
                archived._grants.Add(keeps
                    ? grant
                    : new Grant(grant.Action, grant.Subject, ArchivedRefusal(grant.Action, grant.Subject), null));
            }

            return archived;
        }

        private static Refusal ArchivedRefusal(string action, string subject)
        {
            var item = subject switch
            {
                List => TreeItem.List,
                Card => TreeItem.Card,
                Label => TreeItem.Label,
                Checklist => TreeItem.Checklist,
                Attachment => TreeItem.Attachment,
                Comment => TreeItem.Comment,
                Board or BoardSettings or BoardMember or Invite => TreeItem.Board,
                _ => throw new ArgumentOutOfRangeException(nameof(subject), subject, "No archived message for this subject.")
            };
            return new Refusal(ErrorCodes.Archived, action == Archive
                ? ArchiveErrors.RestoreFirstMessage(TreeItem.Board, item)
                : ArchiveErrors.ReadOnlyMessage(TreeItem.Board, item));
        }

        // CASL lets a later rule override an earlier one, so every inverted rule goes after every allowed one.
        public List<AbilityRuleDto> Rules() =>
            _grants
                .GroupBy(grant => (Inverted: grant.Refusal is not null, grant.Refusal?.Message, Key(grant.Conditions)))
                .OrderBy(group => group.Key.Inverted)
                .SelectMany(group => Merge(group.ToList()))
                .ToList();

        private static IEnumerable<AbilityRuleDto> Merge(List<Grant> group)
        {
            var first = group[0];
            return group
                .GroupBy(grant => grant.Subject)
                .Select(bySubject => (
                    Subject: bySubject.Key,
                    Actions: Actions.Where(action => bySubject.Any(grant => grant.Action == action)).ToList()))
                .GroupBy(entry => string.Join(",", entry.Actions))
                .Select(sameActions => (
                    sameActions.First().Actions,
                    Subjects: Subjects.Where(subject => sameActions.Any(entry => entry.Subject == subject)).ToList()))
                .OrderBy(rule => Array.IndexOf(Subjects, rule.Subjects[0]))
                .Select(rule => new AbilityRuleDto(
                    rule.Actions,
                    rule.Subjects,
                    first.Conditions,
                    first.Refusal is null ? null : true,
                    first.Refusal?.Message));
        }

        private static string Key(Dictionary<string, object>? conditions) =>
            conditions is null ? "" : JsonSerializer.Serialize(conditions);
    }
}
