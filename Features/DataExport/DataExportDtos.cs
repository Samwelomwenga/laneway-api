using System.Text.Json.Nodes;

namespace Laneway.Api;

public sealed record ExportProfile(
    string FirstName,
    string LastName,
    string Username,
    string Email,
    string? PhoneNumber,
    Uri? ProfilePictureUrl,
    string? Bio,
    string Language,
    string TimeZone,
    string? Location,
    bool Verified,
    DateTime CreatedAt,
    DateTime? AgeConfirmedAt,
    DateTime? DeletionDate,
    bool PasswordSet,
    DateTime? PasswordLastChangedAt,
    DateTime? PasswordAddedAt,
    string? GoogleAccountId,
    DateTime? GoogleLinkedAt,
    int FailedSignInCount,
    DateTime? LastFailedSignInAt,
    DateTime? SignInBlockedUntil,
    IReadOnlyList<ExportAccount> Accounts);

public sealed record ExportAccount(Guid Id, string Name, DateTime CreatedAt);

public sealed record ExportSession(
    DateTime CreatedAt,
    DateTime LastUsedAt,
    DateTime ExpiresAt,
    DateTime? EndedAt,
    SessionEndReason? EndReason,
    string UserAgent);

public sealed record ExportMembership(
    ReaderPlace Place,
    Guid PlaceId,
    string? PlaceName,
    string? WorkspaceName,
    string? Role,
    MemberStatus? Status,
    DateTime? JoinedAt,
    bool FormerReader);

public sealed record ExportTermsAcceptance(DateOnly TermsVersion, DateOnly PrivacyPolicyVersion, DateTime AcceptedAt);

public sealed record ExportWorkspace(
    Guid Id, string Name, string Description, WorkspaceVisibility Visibility, DateTime CreatedAt);

public sealed record ExportBoard(
    Guid Id,
    Guid WorkspaceId,
    string? WorkspaceName,
    string Name,
    string Description,
    BoardVisibility Visibility,
    bool Archived,
    DateTime? ArchivedAt,
    DateTime CreatedAt);

public sealed record ExportList(
    Guid Id,
    Guid BoardId,
    string? BoardName,
    string? WorkspaceName,
    string Name,
    Color? Color,
    bool Archived,
    DateTime? ArchivedAt,
    DateTime CreatedAt);

public sealed record ExportCard(
    Guid Id,
    Guid ListId,
    string? ListName,
    string? BoardName,
    string? WorkspaceName,
    string Title,
    string Description,
    DateTime? StartDate,
    DateTime? DueDate,
    bool IsDueComplete,
    int? DueReminderMinutes,
    Color? CoverColor,
    bool Archived,
    DateTime? ArchivedAt,
    DateTime CreatedAt,
    IReadOnlyList<string> Labels,
    IReadOnlyList<ExportChecklist> Checklists);

public sealed record ExportChecklist(Guid Id, string Name, bool Archived, IReadOnlyList<ExportCheckItem> Items);

public sealed record ExportCheckItem(Guid Id, string Name, bool IsChecked);

public sealed record ExportComment(
    Guid Id,
    Guid? CardId,
    string? CardTitle,
    string? BoardName,
    string? WorkspaceName,
    string Author,
    string? Text,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record ExportAttachment(
    Guid Id,
    Guid CardId,
    string? CardTitle,
    string? BoardName,
    string? WorkspaceName,
    AttachmentKind Kind,
    string Name,
    string? Url,
    string? FileName,
    string? MimeType,
    int? Bytes,
    DateTime CreatedAt,
    string? File,
    bool Missing);

public sealed record ExportActivity(
    Guid Id,
    ActivityType Type,
    DateTime CreatedAt,
    string Actor,
    Guid? WorkspaceId,
    Guid? BoardId,
    Guid? ListId,
    Guid? CardId,
    JsonNode? Data);

public sealed record ExportDelivery(
    MessageType Type, MessageChannel Channel, DeliveryStatus Status, string? Address, DateTime CreatedAt);

public sealed record ExportInviteReceived(
    Guid Id, InvitePlace Place, string? PlaceName, string Role, string InvitedBy, DateTime CreatedAt, DateTime ExpiresAt);

public sealed record ExportInviteSent(
    Guid Id, InvitePlace Place, string? PlaceName, string Role, string Invitee, DateTime CreatedAt, DateTime ExpiresAt);

public sealed record ExportSuppression(SuppressionKind Kind, DateTime SuppressedAt);

public sealed record ExportManifest(
    int FormatVersion, DateTime ExportedAt, DateOnly PrivacyPolicyVersion, IReadOnlyList<ExportManifestFile> Files);

public sealed record ExportManifestFile(string Path, int Count);
