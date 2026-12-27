using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

/// <summary>
/// Someone at a user's unlocked browser can add a password the user doesn't know. So a password added in settings
/// can't undo an email change until it is 7 days old, and Google stays linked until then.
/// </summary>
public static class PasswordTrust
{
    public static readonly TimeSpan Wait = PasswordHistoryEntry.RecentWindow;

    public static async Task<bool> HadRecentPasswordAsync(ApplicationDbContext database, Guid userId, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(database);

        if (await TrustedAtAsync(database, userId, now) is not null)
        {
            return false;
        }

        var since = now - PasswordHistoryEntry.RecentWindow;
        return await database.Users.AnyAsync(u => u.Id == userId && u.PasswordHash != null)
            || await database.PasswordHistory.AnyAsync(h => h.UserId == userId && h.ReplacedAt >= since);
    }

    /// <summary>Null when nothing would need Google to undo an email change.</summary>
    public static async Task<DateTime?> GoogleUnlinkableAtAsync(ApplicationDbContext database, Guid userId, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(database);

        var trustedAt = await TrustedAtAsync(database, userId, now);
        var linkExpiresAt = await database.AuthTokens
            .Where(t => t.UserId == userId && t.HadRecentPassword == false && t.ExpiresAt > now)
            .MaxAsync(t => (DateTime?)t.ExpiresAt);
        return trustedAt > linkExpiresAt ? trustedAt : linkExpiresAt ?? trustedAt;
    }

    private static async Task<DateTime?> TrustedAtAsync(ApplicationDbContext database, Guid userId, DateTime now)
    {
        var addedAfter = now - Wait;
        return await database.Users
            .Where(u => u.Id == userId && u.PasswordAddedAt > addedAfter)
            .Select(u => u.PasswordAddedAt)
            .SingleOrDefaultAsync() + Wait;
    }
}
