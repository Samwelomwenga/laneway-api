using System.Linq.Expressions;

namespace Laneway.Api;

public class User : BaseEntity
{
    public const string DeletedFirstName = "Deleted";
    public const string DeletedLastName = "user";
    public const string DeletedUsername = "deleted-user";

    public static readonly TimeSpan DeletionWindow = TimeSpan.FromDays(14);

    public static DateTime DeletionDateFrom(DateTime now)
    {
        var date = now + DeletionWindow;
        return new DateTime(date.Ticks - (date.Ticks % TimeSpan.TicksPerMicrosecond), DateTimeKind.Utc);
    }

    public static Expression<Func<User, bool>> DueForPurgeAt(DateTime now) =>
        user => user.DeletionDate <= now && user.PurgedAt == null;

    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public required string Username { get; set; }
    public required string Email { get; set; }
    public required string? PasswordHash { get; set; }

    /// <summary>
    /// When the user added a password from a signed-in session. Null when they signed up with one, or set theirs
    /// through a link sent to their email, since that proves they hold the address.
    /// </summary>
    public DateTime? PasswordAddedAt { get; set; }

    public string? PhoneNumber { get; set; }
    public Uri? ProfilePictureUrl { get; set; }
    public string? Bio { get; set; }
    public required string Language { get; set; }
    public required string TimeZone { get; set; }
    public string? Location { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime? DeletionDate { get; set; }
    public DateTime? PurgedAt { get; set; }
    public bool Verified { get; set; }
    public int FailedSignInCount { get; set; }
    public DateTime? LastFailedSignInAt { get; set; }
    public DateTime? SignInBlockedUntil { get; set; }
    public DateTime? AgeConfirmedAt { get; set; }
    public ICollection<Account>? Accounts { get; set; }
}
