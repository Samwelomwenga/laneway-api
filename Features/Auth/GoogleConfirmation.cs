using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public static class GoogleConfirmation
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// False when the session has no live mark. Call it after every other check passes, so a refused action leaves
    /// the mark for the next try.
    /// </summary>
    public static async Task<bool> TrySpendAsync(ApplicationDbContext database, Guid sessionId, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(database);

        var expired = now - Lifetime;
        return await database.Sessions
            .Where(Session.ActiveAt(now))
            .Where(s => s.Id == sessionId && s.GoogleConfirmedAt > expired)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.GoogleConfirmedAt, (DateTime?)null)) == 1;
    }
}
