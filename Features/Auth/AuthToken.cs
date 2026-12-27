using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Laneway.Api;

public enum AuthTokenKind
{
    Verification,
    Reset,
    ChangeEmail,
    Undo,
    DeleteRequest
}

public class AuthToken
{
    public static readonly TimeSpan VerificationLifetime = TimeSpan.FromHours(24);

    public static readonly TimeSpan ResetLifetime = TimeSpan.FromHours(1);

    public static readonly TimeSpan ChangeEmailLifetime = TimeSpan.FromHours(24);

    public static readonly TimeSpan UndoLifetime = TimeSpan.FromDays(7);

    public static readonly TimeSpan DeleteRequestLifetime = TimeSpan.FromHours(1);

    public const int UndoWrongPasswordLimit = 5;

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public AuthTokenKind Kind { get; set; }
    public required byte[] TokenHash { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }

    /// <summary>The address a change-email token moves to, or the one an undo token restores. Never on <see cref="User"/>.</summary>
    public string? Email { get; set; }

    public int WrongPasswordCount { get; set; }

    /// <summary>
    /// Only on change-email and undo tokens: whether the user had a password in the 7 days before they asked for the
    /// change. When false, only a Google confirmation undoes it. Null on a link sent before Laneway stored this, which
    /// takes a recent password.
    /// </summary>
    public bool? HadRecentPassword { get; set; }

    public bool UndoNeedsGoogle => HadRecentPassword == false;

    public static (AuthToken Row, string Value) Issue(
        Guid userId, AuthTokenKind kind, TimeSpan lifetime, DateTime now, string? email = null)
    {
        var value = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var row = new AuthToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Kind = kind,
            TokenHash = Hash(value),
            CreatedAt = now,
            ExpiresAt = now + lifetime,
            Email = email
        };
        return (row, value);
    }

    public static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
