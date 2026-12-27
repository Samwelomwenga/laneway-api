using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace Laneway.Api;

public enum GoogleFlowPurpose
{
    SignIn,
    Confirm,
    Link,
    Undo
}

public enum GoogleReturnPlace
{
    Profile,
    Email,
    Password,
    Leave,
    PendingDeletion,
    AcceptTerms
}

public sealed record GoogleFlowSession(Guid UserId, Guid SessionId);

public sealed record GoogleFlowUndo(Guid UserId, string Token);

public sealed record GoogleFlow(
    GoogleFlowPurpose Purpose,
    string State,
    string Nonce,
    string Verifier,
    string ReturnTo,
    DateTime ExpiresAt,
    GoogleFlowSession? Session = null,
    GoogleFlowUndo? Undo = null)
{
    /// <summary>
    /// Counted in the bytes the JSON takes. A browser drops a cookie over 4,096 bytes, and the encrypted flow has to
    /// fit in one.
    /// </summary>
    public const int ReturnToLength = 1024;

    public const string Root = "/";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public string ErrorPage() => Purpose == GoogleFlowPurpose.SignIn ? AppRoutes.SignIn : ReturnTo;

    public Guid? AskedBy() => Session?.UserId ?? Undo?.UserId;

    public string Challenge() => WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));
}

public sealed class GoogleFlowCookies(IDataProtectionProvider protection, TimeProvider time)
{
    private readonly SealedJson<GoogleFlow> _sealed = new(protection, "Laneway.GoogleFlow");

    public GoogleFlow Start(string? returnTo) =>
        Start(GoogleFlowPurpose.SignIn, IsLocalPath(returnTo) ? returnTo! : GoogleFlow.Root);

    public GoogleFlow StartConfirm(GoogleFlowSession session, GoogleReturnPlace returnTo) =>
        Start(GoogleFlowPurpose.Confirm, RouteOf(returnTo)) with { Session = session };

    public GoogleFlow StartLink(GoogleFlowSession session) =>
        Start(GoogleFlowPurpose.Link, AppRoutes.PasswordSettings) with { Session = session };

    public GoogleFlow StartUndo(GoogleFlowUndo undo) =>
        Start(GoogleFlowPurpose.Undo, AppRoutes.UndoEmailChange) with { Undo = undo };

    /// <summary>
    /// Null when the cookie is missing, forged or expired. It checks no state, so use it only to say what a failed
    /// flow was for.
    /// </summary>
    public GoogleFlow? Peek(string? cookie) =>
        _sealed.Open(cookie) is { } flow && flow.ExpiresAt > time.GetUtcNow().UtcDateTime ? flow : null;

    public string Protect(GoogleFlow flow) => _sealed.Seal(flow);

    public GoogleFlow Open(string? cookie, string? state)
    {
        var flow = _sealed.Open(cookie) ?? throw new GoogleFlowException(GoogleFailure.MissingFlow);
        if (flow.ExpiresAt <= time.GetUtcNow().UtcDateTime)
        {
            throw new GoogleFlowException(GoogleFailure.ExpiredFlow);
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(state ?? string.Empty), Encoding.UTF8.GetBytes(flow.State))
            ? flow
            : throw new GoogleFlowException(GoogleFailure.StateMismatch);
    }

    private GoogleFlow Start(GoogleFlowPurpose purpose, string returnTo) => new(
        purpose, Secret(), Secret(), Secret(), returnTo, time.GetUtcNow().UtcDateTime + GoogleFlow.Lifetime);

    private static string RouteOf(GoogleReturnPlace place) => place switch
    {
        GoogleReturnPlace.Profile => AppRoutes.ProfileSettings,
        GoogleReturnPlace.Email => AppRoutes.EmailSettings,
        GoogleReturnPlace.Password => AppRoutes.PasswordSettings,
        GoogleReturnPlace.Leave => AppRoutes.LeaveSettings,
        GoogleReturnPlace.PendingDeletion or GoogleReturnPlace.AcceptTerms => AppRoutes.GateScreens,
        _ => throw new ArgumentOutOfRangeException(nameof(place), place, null)
    };

    // A browser reads // and /\ as the start of another host.
    private static bool IsLocalPath(string? returnTo) =>
        returnTo is ['/', ..] and not ['/', '/' or '\\', ..]
        && SealedJson<GoogleFlow>.BytesOf(returnTo) <= GoogleFlow.ReturnToLength;

    private static string Secret() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
}
