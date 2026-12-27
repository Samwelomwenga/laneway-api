namespace Laneway.Api;

public sealed record ExportFileNote(string Path, Type Item, string About, IReadOnlyDictionary<string, string> Fields);

public static class ExportLayout
{
    public const int FormatVersion = 1;

    public const string Profile = "account/profile.json";
    public const string Sessions = "account/sessions.json";
    public const string Memberships = "account/memberships.json";
    public const string TermsAcceptances = "account/terms-acceptances.json";
    public const string Workspaces = "work/workspaces.json";
    public const string Boards = "work/boards.json";
    public const string Lists = "work/lists.json";
    public const string Cards = "work/cards.json";
    public const string Comments = "work/comments.json";
    public const string Attachments = "work/attachments.json";
    public const string Activity = "activity.json";
    public const string Deliveries = "email/deliveries.json";
    public const string InvitesReceived = "email/invites-received.json";
    public const string InvitesSent = "email/invites-sent.json";
    public const string Suppression = "email/suppression.json";
    public const string Readme = "README.txt";
    public const string Manifest = "manifest.json";

    private const string Archived = "true when the item is archived. Archived items are still yours";
    private const string ArchivedAt = "when it was archived, or null";
    private const string CreatedAt = "when it was created";
    private const string WorkspaceName = "the name of its workspace today, or null if the workspace is gone";
    private const string BoardName = "the name of its board today, or null if the board is gone";

    public static IReadOnlyList<ExportFileNote> Files { get; } =
    [
        new(Profile, typeof(ExportProfile), "Your account. One object, not a list.", new Dictionary<string, string>
        {
            ["firstName"] = "your first name",
            ["lastName"] = "your last name",
            ["username"] = "your username",
            ["email"] = "the address you sign in with",
            ["phoneNumber"] = "your phone number, if you gave one",
            ["profilePictureUrl"] = "the link to your picture, either one you gave or your Google photo. Laneway never stores the image",
            ["bio"] = "your bio",
            ["language"] = "your language setting",
            ["timeZone"] = "your time zone setting",
            ["location"] = "your location, if you gave one",
            ["verified"] = "true once you confirmed your email address",
            ["createdAt"] = "when you signed up",
            ["ageConfirmedAt"] = "when you confirmed you are 18 or older",
            ["deletionDate"] = "the date your account will be deleted, if you asked to leave",
            ["passwordSet"] = "true when your account has a password. The password itself is never stored, only a hash, and the hash is not in this download",
            ["passwordLastChangedAt"] = "when you last changed your password, if that was in the last 14 days. Laneway keeps no older record",
            ["passwordAddedAt"] = "when you added a password in settings, or null if you signed up with one or set it through an emailed link",
            ["googleAccountId"] = "the id Google gives the Google account you sign in with, or null if none is linked. Google calls it sub",
            ["googleLinkedAt"] = "when Google was linked to your account, or null if it is not",
            ["failedSignInCount"] = "wrong passwords in a row since your last good sign-in",
            ["lastFailedSignInAt"] = "the last wrong password",
            ["signInBlockedUntil"] = "when a sign-in block from wrong passwords ends, if one is on",
            ["accounts"] = "the accounts tied to your user",
            ["accounts.id"] = "the account's id",
            ["accounts.name"] = "the account's name",
            ["accounts.createdAt"] = "when the account was created"
        }),
        new(Sessions, typeof(ExportSession), "Your sign-in sessions. Laneway keeps a session 30 days after it ends.", new Dictionary<string, string>
        {
            ["createdAt"] = "when you signed in",
            ["lastUsedAt"] = "the last request the session made",
            ["expiresAt"] = "when the session would end on its own",
            ["endedAt"] = "when it ended, or null if it is still on",
            ["endReason"] = "why it ended, such as signing out",
            ["userAgent"] = "the browser or app that signed in, as it named itself"
        }),
        new(Memberships, typeof(ExportMembership), "Workspaces and boards you belong to, and deleted ones you could read before they went.", new Dictionary<string, string>
        {
            ["place"] = "Workspace or Board",
            ["placeId"] = "the workspace's or board's id",
            ["placeName"] = "its name today, or null once it is deleted",
            ["workspaceName"] = "for a board, its workspace's name",
            ["role"] = "your role there",
            ["status"] = "your membership status",
            ["joinedAt"] = "when you joined",
            ["formerReader"] = "true when the place was deleted and you could read it. Laneway keeps this 90 days after the deletion"
        }),
        new(TermsAcceptances, typeof(ExportTermsAcceptance), "Each time you accepted the terms.", new Dictionary<string, string>
        {
            ["termsVersion"] = "the date of the terms you accepted",
            ["privacyPolicyVersion"] = "the date of the privacy policy shown with them",
            ["acceptedAt"] = "when you accepted"
        }),
        new(Workspaces, typeof(ExportWorkspace), "Workspaces you created.", new Dictionary<string, string>
        {
            ["id"] = "the workspace's id",
            ["name"] = "its name",
            ["description"] = "its description",
            ["visibility"] = "who can see it",
            ["createdAt"] = CreatedAt
        }),
        new(Boards, typeof(ExportBoard), "Boards you created.", new Dictionary<string, string>
        {
            ["id"] = "the board's id",
            ["workspaceId"] = "its workspace's id",
            ["workspaceName"] = WorkspaceName,
            ["name"] = "its name",
            ["description"] = "its description",
            ["visibility"] = "who can see it",
            ["archived"] = Archived,
            ["archivedAt"] = ArchivedAt,
            ["createdAt"] = CreatedAt
        }),
        new(Lists, typeof(ExportList), "Lists you created.", new Dictionary<string, string>
        {
            ["id"] = "the list's id",
            ["boardId"] = "its board's id",
            ["boardName"] = BoardName,
            ["workspaceName"] = WorkspaceName,
            ["name"] = "its name",
            ["color"] = "its color, if it has one",
            ["archived"] = Archived,
            ["archivedAt"] = ArchivedAt,
            ["createdAt"] = CreatedAt
        }),
        new(Cards, typeof(ExportCard), "Cards you created, as they read today, even if someone else edited them since.", new Dictionary<string, string>
        {
            ["id"] = "the card's id",
            ["listId"] = "its list's id",
            ["listName"] = "its list's name",
            ["boardName"] = BoardName,
            ["workspaceName"] = WorkspaceName,
            ["title"] = "its title",
            ["description"] = "its description",
            ["startDate"] = "its start date",
            ["dueDate"] = "its due date",
            ["isDueComplete"] = "true when it is marked done",
            ["dueReminderMinutes"] = "how many minutes before the due date a reminder goes",
            ["coverColor"] = "its cover color",
            ["archived"] = Archived,
            ["archivedAt"] = ArchivedAt,
            ["createdAt"] = CreatedAt,
            ["labels"] = "the names of its labels",
            ["checklists"] = "its checklists",
            ["checklists.id"] = "the checklist's id",
            ["checklists.name"] = "the checklist's name",
            ["checklists.archived"] = "true when the checklist is archived",
            ["checklists.items"] = "the checklist's items",
            ["checklists.items.id"] = "the item's id",
            ["checklists.items.name"] = "the item's text",
            ["checklists.items.isChecked"] = "true when the item is checked"
        }),
        new(Comments, typeof(ExportComment), "Comments you wrote, wherever they are.", new Dictionary<string, string>
        {
            ["id"] = "the comment's id",
            ["cardId"] = "the card it is on",
            ["cardTitle"] = "the card's title",
            ["boardName"] = "the card's board",
            ["workspaceName"] = "the card's workspace",
            ["author"] = "who wrote it",
            ["text"] = "the comment as written",
            ["createdAt"] = "when it was written",
            ["updatedAt"] = "when it was last edited"
        }),
        new(Attachments, typeof(ExportAttachment), "Files and links you attached to cards.", new Dictionary<string, string>
        {
            ["id"] = "the attachment's id",
            ["cardId"] = "the card it is on",
            ["cardTitle"] = "the card's title",
            ["boardName"] = "the card's board",
            ["workspaceName"] = "the card's workspace",
            ["kind"] = "File or Link",
            ["name"] = "the name shown on the card",
            ["url"] = "for a link, where it points",
            ["fileName"] = "for a file, the name it had when you uploaded it",
            ["mimeType"] = "for a file, its type",
            ["bytes"] = "for a file, its size",
            ["createdAt"] = "when you attached it",
            ["file"] = "for a file, where it is in this download",
            ["missing"] = "true when Laneway could not read the file, so it is not in this download"
        }),
        new(Activity, typeof(ExportActivity), "Changes you made, and changes others made that name you, such as adding you to a board.", new Dictionary<string, string>
        {
            ["id"] = "the entry's id",
            ["type"] = "what happened",
            ["createdAt"] = "when",
            ["actor"] = "who did it",
            ["workspaceId"] = "the workspace it happened in",
            ["boardId"] = "the board it happened in",
            ["listId"] = "the list it happened in",
            ["cardId"] = "the card it happened to",
            ["data"] = "the details, with names as they were at the time and old values of what changed"
        }),
        new(Deliveries, typeof(ExportDelivery), "Email Laneway sent you in the last 30 days. The bodies are not kept.", new Dictionary<string, string>
        {
            ["type"] = "which email it was",
            ["channel"] = "how it was sent",
            ["status"] = "whether it was sent",
            ["address"] = "the address it went to",
            ["createdAt"] = "when it was queued"
        }),
        new(InvitesReceived, typeof(ExportInviteReceived), "Invites to your address that are not accepted yet.", new Dictionary<string, string>
        {
            ["id"] = "the invite's id",
            ["place"] = "Workspace or Board",
            ["placeName"] = "the place's name",
            ["role"] = "the role offered",
            ["invitedBy"] = "who invited you",
            ["createdAt"] = "when the invite was made",
            ["expiresAt"] = "when it stops working"
        }),
        new(InvitesSent, typeof(ExportInviteSent), "Invites you sent that are not accepted yet.", new Dictionary<string, string>
        {
            ["id"] = "the invite's id",
            ["place"] = "Workspace or Board",
            ["placeName"] = "the place's name",
            ["role"] = "the role offered",
            ["invitee"] = "the address invited, masked because it is someone else's",
            ["createdAt"] = "when you sent it",
            ["expiresAt"] = "when it stops working"
        }),
        new(Suppression, typeof(ExportSuppression), "Whether Laneway stopped emailing your address, and why.", new Dictionary<string, string>
        {
            ["kind"] = "why: a hard bounce, a spam report, a block, or an unsubscribe",
            ["suppressedAt"] = "when"
        })
    ];
}
