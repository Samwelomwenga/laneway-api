namespace Laneway.Api;

public class User : BaseEntity
{
    public static readonly TimeSpan DeletionWindow = TimeSpan.FromDays(14);

    public static DateTime DeletionDateFrom(DateTime now)
    {
        var date = now + DeletionWindow;
        return new DateTime(date.Ticks - (date.Ticks % TimeSpan.TicksPerMicrosecond), DateTimeKind.Utc);
    }

    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public required string Username { get; set; }
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    public string? PhoneNumber { get; set; }
    public Uri? ProfilePictureUrl { get; set; }
    public string? Bio { get; set; }
    public required string Language { get; set; }
    public required string TimeZone { get; set; }
    public string? Location { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime? DeletionDate { get; set; }
    public bool Verified { get; set; }
    public int FailedSignInCount { get; set; }
    public DateTime? LastFailedSignInAt { get; set; }
    public DateTime? SignInBlockedUntil { get; set; }
    public DateTime? AgeConfirmedAt { get; set; }
    public ICollection<Account>? Accounts { get; set; }
}
