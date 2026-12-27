using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public sealed record ExportUpload(Guid AttachmentId, string Name, string ObjectKey, string Path);

public sealed record ExportContents(
    string Username,
    ExportProfile Profile,
    IReadOnlyList<ExportSession> Sessions,
    IReadOnlyList<ExportMembership> Memberships,
    IReadOnlyList<ExportTermsAcceptance> TermsAcceptances,
    IReadOnlyList<ExportWorkspace> Workspaces,
    IReadOnlyList<ExportBoard> Boards,
    IReadOnlyList<ExportList> Lists,
    IReadOnlyList<ExportCard> Cards,
    IReadOnlyList<ExportComment> Comments,
    IReadOnlyList<ExportAttachment> Attachments,
    IReadOnlyList<ExportActivity> Activity,
    IReadOnlyList<ExportDelivery> Deliveries,
    IReadOnlyList<ExportInviteReceived> InvitesReceived,
    IReadOnlyList<ExportInviteSent> InvitesSent,
    IReadOnlyList<ExportSuppression> Suppression,
    IReadOnlyList<ExportUpload> Uploads);

public sealed class ExportReader(ApplicationDbContext context)
{
    public Task<ExportContents> ReadAsync(Guid userId, Random random, CancellationToken token) =>
        Snapshots.ReadAsync(context, () => ReadRowsAsync(userId, random, token));

    private async Task<ExportContents> ReadRowsAsync(Guid userId, Random random, CancellationToken token)
    {
        var user = await context.Users.AsNoTracking().SingleAsync(u => u.Id == userId, token);
        var email = user.Email;
        var accounts = await context.Accounts.AsNoTracking()
            .Where(a => a.UserId == userId)
            .OrderBy(a => a.CreatedAt)
            .Select(a => new ExportAccount(a.Id, a.Name, a.CreatedAt))
            .ToListAsync(token);
        var google = await context.ExternalLogins.AsNoTracking()
            .SingleOrDefaultAsync(l => l.UserId == userId && l.Provider == ExternalLoginProvider.Google, token);
        var passwordChangedAt = await context.PasswordHistory
            .Where(h => h.UserId == userId)
            .MaxAsync(h => (DateTime?)h.ReplacedAt, token);

        var sessions = await context.Sessions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.CreatedAt)
            .Select(s => new ExportSession(s.CreatedAt, s.LastUsedAt, s.ExpiresAt, s.EndedAt, s.EndReason, s.UserAgent))
            .ToListAsync(token);

        var memberships = await ReadMembershipsAsync(userId, token);
        var acceptances = await context.TermsAcceptances.AsNoTracking()
            .Where(a => a.UserId == userId)
            .OrderBy(a => a.AcceptedAt)
            .Select(a => new ExportTermsAcceptance(a.TermsVersion, a.PrivacyPolicyVersion, a.AcceptedAt))
            .ToListAsync(token);

        var workspaces = await context.WorkSpaces.AsNoTracking()
            .Where(w => w.CreatedBy == userId)
            .OrderBy(w => w.CreatedAt)
            .Select(w => new ExportWorkspace(w.Id, w.Name, w.Description, w.Visibility, w.CreatedAt))
            .ToListAsync(token);
        var boards = await context.Boards.AsNoTracking()
            .Where(b => b.CreatedBy == userId)
            .OrderBy(b => b.CreatedAt)
            .Select(b => new ExportBoard(
                b.Id,
                b.WorkspaceId,
                context.WorkSpaces.Where(w => w.Id == b.WorkspaceId).Select(w => w.Name).FirstOrDefault(),
                b.Name,
                b.Description,
                b.Visibility,
                b.ArchivedAt != null,
                b.ArchivedAt,
                b.CreatedAt))
            .ToListAsync(token);
        var lists = await context.Lists.AsNoTracking()
            .Where(l => l.CreatedBy == userId)
            .OrderBy(l => l.CreatedAt)
            .Select(l => new ExportList(
                l.Id,
                l.BoardId,
                context.Boards.Where(b => b.Id == l.BoardId).Select(b => b.Name).FirstOrDefault(),
                context.Boards.Where(b => b.Id == l.BoardId)
                    .SelectMany(b => context.WorkSpaces.Where(w => w.Id == b.WorkspaceId).Select(w => w.Name))
                    .FirstOrDefault(),
                l.Name,
                l.Color,
                l.ArchivedAt != null,
                l.ArchivedAt,
                l.CreatedAt))
            .ToListAsync(token);
        var cards = await ReadCardsAsync(userId, token);
        var (attachments, uploads) = await ReadAttachmentsAsync(userId, token);

        var commentRows = await context.ActivityEntries.AsNoTracking()
            .Where(e => e.Type == ActivityType.Comment && (e.CreatedBy == userId || e.UserIds.Contains(userId)))
            .OrderBy(e => e.CreatedAt)
            .Select(e => new
            {
                Entry = e,
                CardTitle = context.Cards.Where(c => c.Id == e.CardId).Select(c => c.Title).FirstOrDefault(),
                BoardName = context.Boards.Where(b => b.Id == e.BoardId).Select(b => b.Name).FirstOrDefault(),
                WorkspaceName = context.WorkSpaces.Where(w => w.Id == e.WorkspaceId).Select(w => w.Name).FirstOrDefault()
            })
            .ToListAsync(token);
        var activityRows = await context.ActivityEntries.AsNoTracking()
            .Where(e => e.Type != ActivityType.Comment && e.UserIds.Contains(userId))
            .OrderBy(e => e.CreatedAt)
            .ToListAsync(token);

        var deliveries = await context.Deliveries.AsNoTracking()
            .Where(d => d.UserId == userId || d.Address == email)
            .OrderBy(d => d.CreatedAt)
            .Select(d => new ExportDelivery(d.Type, d.Channel, d.Status, d.Address, d.CreatedAt))
            .ToListAsync(token);
        var received = await InvitesAsync(context.Invites.Where(i => i.Email == email), token);
        var sent = await InvitesAsync(context.Invites.Where(i => i.InvitedBy == userId), token);
        var hash = Suppressions.Hash(email);
        var suppression = await context.Suppressions.AsNoTracking()
            .Where(s => s.AddressHash == hash)
            .OrderBy(s => s.SuppressedAt)
            .Select(s => new ExportSuppression(s.Kind, s.SuppressedAt))
            .ToListAsync(token);

        var labels = new ExportLabels(
            userId,
            activityRows.SelectMany(e => e.UserIds.Append(e.CreatedBy))
                .Concat(commentRows.Select(c => c.Entry.CreatedBy))
                .Concat(received.Select(i => i.Invite.InvitedBy)),
            random);

        return new ExportContents(
            user.Username,
            new ExportProfile(
                user.FirstName,
                user.LastName,
                user.Username,
                user.Email,
                string.IsNullOrEmpty(user.PhoneNumber) ? null : user.PhoneNumber,
                user.ProfilePictureUrl,
                string.IsNullOrEmpty(user.Bio) ? null : user.Bio,
                user.Language,
                user.TimeZone,
                user.Location,
                user.Verified,
                user.CreatedAt,
                user.AgeConfirmedAt,
                user.DeletionDate,
                user.PasswordHash is not null,
                passwordChangedAt,
                user.PasswordAddedAt,
                google?.Subject,
                google?.LinkedAt,
                user.FailedSignInCount,
                user.LastFailedSignInAt,
                user.SignInBlockedUntil,
                accounts),
            sessions,
            memberships,
            acceptances,
            workspaces,
            boards,
            lists,
            cards,
            commentRows.ConvertAll(row => new ExportComment(
                row.Entry.Id,
                row.Entry.CardId,
                row.CardTitle ?? Copied(row.Entry.Data, "card", "title"),
                row.BoardName ?? Copied(row.Entry.Data, "board", "name"),
                row.WorkspaceName ?? Copied(row.Entry.Data, "workspace", "name"),
                labels.For(row.Entry.CreatedBy),
                row.Entry.Text,
                row.Entry.CreatedAt,
                row.Entry.UpdatedAt)),
            attachments,
            activityRows.ConvertAll(entry => new ExportActivity(
                entry.Id,
                entry.Type,
                entry.CreatedAt,
                labels.For(entry.CreatedBy),
                entry.WorkspaceId,
                entry.BoardId,
                entry.ListId,
                entry.CardId,
                labels.Relabel(entry.Data.RootElement))),
            deliveries,
            received.ConvertAll(row => new ExportInviteReceived(
                row.Invite.Id, Place(row.Invite), row.PlaceName, row.Invite.Role, labels.For(row.Invite.InvitedBy),
                row.Invite.CreatedAt, row.Invite.ExpiresAt)),
            sent.ConvertAll(row => new ExportInviteSent(
                row.Invite.Id, Place(row.Invite), row.PlaceName, row.Invite.Role, ExportNames.Masked(row.Invite.Email),
                row.Invite.CreatedAt, row.Invite.ExpiresAt)),
            suppression,
            uploads);
    }

    private async Task<List<ExportMembership>> ReadMembershipsAsync(Guid userId, CancellationToken token)
    {
        var workspaces = await context.WorkspaceMembers.AsNoTracking()
            .Where(m => m.UserId == userId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new ExportMembership(
                ReaderPlace.Workspace,
                m.WorkspaceId,
                context.WorkSpaces.Where(w => w.Id == m.WorkspaceId).Select(w => w.Name).FirstOrDefault(),
                null,
                m.Role.ToString(),
                m.Status,
                m.CreatedAt,
                false))
            .ToListAsync(token);
        var boards = await context.BoardMembers.AsNoTracking()
            .Where(m => m.UserId == userId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new ExportMembership(
                ReaderPlace.Board,
                m.BoardId,
                context.Boards.Where(b => b.Id == m.BoardId).Select(b => b.Name).FirstOrDefault(),
                context.Boards.Where(b => b.Id == m.BoardId)
                    .SelectMany(b => context.WorkSpaces.Where(w => w.Id == b.WorkspaceId).Select(w => w.Name))
                    .FirstOrDefault(),
                m.Role.ToString(),
                m.Status,
                m.CreatedAt,
                false))
            .ToListAsync(token);
        var former = await context.FormerReaders.AsNoTracking()
            .Where(r => r.UserId == userId)
            .Select(r => new ExportMembership(r.PlaceType, r.PlaceId, null, null, null, null, null, true))
            .ToListAsync(token);
        return [.. workspaces, .. boards, .. former];
    }

    private async Task<List<ExportCard>> ReadCardsAsync(Guid userId, CancellationToken token)
    {
        var rows = await context.Cards.AsNoTracking()
            .Where(c => c.CreatedBy == userId)
            .OrderBy(c => c.CreatedAt)
            .Select(c => new
            {
                Card = c,
                Labels = c.Labels.OrderBy(l => l.Name).Select(l => l.Name).ToList(),
                ListName = context.Lists.Where(l => l.Id == c.ListId).Select(l => l.Name).FirstOrDefault(),
                BoardName = context.Lists.Where(l => l.Id == c.ListId)
                    .SelectMany(l => context.Boards.Where(b => b.Id == l.BoardId).Select(b => b.Name))
                    .FirstOrDefault(),
                WorkspaceName = context.Lists.Where(l => l.Id == c.ListId)
                    .SelectMany(l => context.Boards.Where(b => b.Id == l.BoardId))
                    .SelectMany(b => context.WorkSpaces.Where(w => w.Id == b.WorkspaceId).Select(w => w.Name))
                    .FirstOrDefault()
            })
            .ToListAsync(token);
        var cardIds = rows.ConvertAll(row => row.Card.Id);
        var checklists = (await context.Checklists.AsNoTracking()
                .Where(checklist => cardIds.Contains(checklist.CardId))
                .Include(checklist => checklist.CheckItems)
                .OrderBy(checklist => checklist.Position)
                .ToListAsync(token))
            .ToLookup(checklist => checklist.CardId);

        return rows.ConvertAll(row => new ExportCard(
            row.Card.Id,
            row.Card.ListId,
            row.ListName,
            row.BoardName,
            row.WorkspaceName,
            row.Card.Title,
            row.Card.Description,
            row.Card.StartDate,
            row.Card.DueDate,
            row.Card.IsDueComplete,
            row.Card.DueReminderMinutes,
            row.Card.CoverColor,
            row.Card.ArchivedAt is not null,
            row.Card.ArchivedAt,
            row.Card.CreatedAt,
            row.Labels,
            [.. checklists[row.Card.Id].Select(checklist => new ExportChecklist(
                checklist.Id,
                checklist.Name,
                checklist.ArchivedAt is not null,
                [.. checklist.CheckItems.OrderBy(item => item.Position)
                    .Select(item => new ExportCheckItem(item.Id, item.Name, item.IsChecked))]))]));
    }

    private async Task<(List<ExportAttachment> Rows, List<ExportUpload> Uploads)> ReadAttachmentsAsync(Guid userId, CancellationToken token)
    {
        var rows = await context.Attachments.AsNoTracking()
            .Where(a => a.CreatedBy == userId)
            .OrderBy(a => a.CreatedAt)
            .Select(a => new
            {
                Attachment = a,
                CardTitle = context.Cards.Where(c => c.Id == a.CardId).Select(c => c.Title).FirstOrDefault(),
                BoardName = context.Cards.Where(c => c.Id == a.CardId)
                    .SelectMany(c => context.Lists.Where(l => l.Id == c.ListId))
                    .SelectMany(l => context.Boards.Where(b => b.Id == l.BoardId).Select(b => b.Name))
                    .FirstOrDefault(),
                WorkspaceName = context.Cards.Where(c => c.Id == a.CardId)
                    .SelectMany(c => context.Lists.Where(l => l.Id == c.ListId))
                    .SelectMany(l => context.Boards.Where(b => b.Id == l.BoardId))
                    .SelectMany(b => context.WorkSpaces.Where(w => w.Id == b.WorkspaceId).Select(w => w.Name))
                    .FirstOrDefault()
            })
            .ToListAsync(token);

        var uploads = rows
            .Where(row => row.Attachment.ObjectKey is not null)
            .Select(row => row.Attachment)
            .Select(a => new ExportUpload(
                a.Id, a.FileName ?? a.Name, a.ObjectKey!, ExportNames.FilePath(a.Id, a.FileName ?? a.Name)))
            .ToList();
        var paths = uploads.ToDictionary(upload => upload.AttachmentId, upload => upload.Path);
        return (rows.ConvertAll(row =>
        {
            var a = row.Attachment;
            return new ExportAttachment(
                a.Id,
                a.CardId,
                row.CardTitle,
                row.BoardName,
                row.WorkspaceName,
                a.Kind,
                a.Name,
                a.Url,
                a.FileName,
                a.MimeType,
                a.Bytes,
                a.CreatedAt,
                paths.GetValueOrDefault(a.Id),
                false);
        }), uploads);
    }

    private sealed record InviteRow(Invite Invite, string? PlaceName);

    private Task<List<InviteRow>> InvitesAsync(IQueryable<Invite> invites, CancellationToken token) =>
        invites.AsNoTracking()
            .OrderBy(i => i.CreatedAt)
            .Select(i => new InviteRow(
                i,
                i.BoardId != null
                    ? context.Boards.Where(b => b.Id == i.BoardId).Select(b => b.Name).FirstOrDefault()
                    : context.WorkSpaces.Where(w => w.Id == i.WorkspaceId).Select(w => w.Name).FirstOrDefault()))
            .ToListAsync(token);

    private static InvitePlace Place(Invite invite) => invite.BoardId is null ? InvitePlace.Workspace : InvitePlace.Board;

    private static string? Copied(JsonDocument data, string item, string field) =>
        data.RootElement.TryGetProperty(item, out var reference)
        && reference.ValueKind == JsonValueKind.Object
        && reference.TryGetProperty(field, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
