using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace Laneway.Api;

public enum GoogleFlowPurpose
{
    SignIn
}

public sealed record GoogleFlow(
    GoogleFlowPurpose Purpose, string State, string Nonce, string Verifier, string ReturnTo, DateTime ExpiresAt)
{
    /// <summary>
    /// Counted in the bytes the JSON takes. A browser drops a cookie over 4,096 bytes, and the encrypted flow has to
    /// fit in one.
    /// </summary>
    public const int ReturnToLength = 1024;

    public const string Root = "/";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public string Challenge() => WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));
}

public sealed class GoogleFlowCookies(IDataProtectionProvider protection, TimeProvider time)
{
    private readonly SealedJson<GoogleFlow> _sealed = new(protection, "Laneway.GoogleFlow");

    public GoogleFlow Start(string? returnTo) => new(
        GoogleFlowPurpose.SignIn,
        Secret(),
        Secret(),
        Secret(),
        IsReturnPlace(returnTo) ? returnTo! : GoogleFlow.Root,
        time.GetUtcNow().UtcDateTime + GoogleFlow.Lifetime);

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

    // A browser reads // and /\ as the start of another host.
    private static bool IsReturnPlace(string? returnTo) =>
        returnTo is ['/', ..] and not ['/', '/' or '\\', ..]
        && SealedJson<GoogleFlow>.BytesOf(returnTo) <= GoogleFlow.ReturnToLength;

    private static string Secret() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
}
