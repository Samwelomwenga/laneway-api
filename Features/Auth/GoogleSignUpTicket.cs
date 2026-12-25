using Microsoft.AspNetCore.DataProtection;

namespace Laneway.Api;

public sealed record GoogleSignUpTicket(
    string Subject,
    string Email,
    bool EmailTrusted,
    string? FirstName,
    string? LastName,
    Uri? PhotoUrl,
    string ReturnTo,
    DateTime ExpiresAt)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
}

public sealed class GoogleSignUpTickets(IDataProtectionProvider protection, TimeProvider time)
{
    // A browser may drop a cookie over 4,096 bytes, counting its name and attributes.
    private const int CookieLength = 3900;

    private readonly SealedJson<GoogleSignUpTicket> _sealed = new(protection, "Laneway.GoogleSignUp");

    public GoogleSignUpTicket Issue(GoogleIdentity identity, string returnTo)
    {
        ArgumentNullException.ThrowIfNull(identity);

        return string.IsNullOrWhiteSpace(identity.Email) || identity.Email.Length > FieldLimits.UserEmail
            ? throw new GoogleFlowException(GoogleFailure.UnusableEmail)
            : new GoogleSignUpTicket(
                identity.Subject,
                identity.Email,
                identity.HasTrustedEmail,
                identity.GivenName?.CutTo(FieldLimits.UserFirstName),
                identity.FamilyName?.CutTo(FieldLimits.UserLastName),
                PhotoOf(identity),
                returnTo,
                time.GetUtcNow().UtcDateTime + GoogleSignUpTicket.Lifetime);
    }

    /// <summary>Drops the photo, then the return place, until the cookie fits in a browser.</summary>
    public string Protect(GoogleSignUpTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var noPhoto = ticket with { PhotoUrl = null };
        return new[] { ticket, noPhoto, noPhoto with { ReturnTo = GoogleFlow.Root } }
            .Select(_sealed.Seal)
            .First(cookie => cookie.Length <= CookieLength);
    }

    public GoogleSignUpTicket Open(string? cookie)
    {
        var ticket = _sealed.Open(cookie) ?? throw new GoogleFlowException(GoogleFailure.MissingTicket);
        return ticket.ExpiresAt > time.GetUtcNow().UtcDateTime
            ? ticket
            : throw new GoogleFlowException(GoogleFailure.ExpiredTicket);
    }

    private static Uri? PhotoOf(GoogleIdentity identity) =>
        Uri.TryCreate(identity.Picture, UriKind.Absolute, out var photo) && photo.Scheme == Uri.UriSchemeHttps
            ? photo
            : null;
}
