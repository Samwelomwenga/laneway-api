using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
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

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public string Challenge() => WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));
}

public sealed class GoogleFlowCookies(IDataProtectionProvider protection, TimeProvider time)
{
    private const string Root = "/";

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly IDataProtector _protector = protection.CreateProtector("Laneway.GoogleFlow");

    public GoogleFlow Start(string? returnTo) => new(
        GoogleFlowPurpose.SignIn,
        Secret(),
        Secret(),
        Secret(),
        IsReturnPlace(returnTo) ? returnTo! : Root,
        time.GetUtcNow().UtcDateTime + GoogleFlow.Lifetime);

    public string Protect(GoogleFlow flow) => _protector.Protect(JsonSerializer.Serialize(flow, Json));

    public GoogleFlow Open(string? cookie, string? state)
    {
        var flow = Unprotect(cookie);
        if (flow.ExpiresAt <= time.GetUtcNow().UtcDateTime)
        {
            throw new GoogleFlowException(GoogleFailure.ExpiredFlow);
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(state ?? string.Empty), Encoding.UTF8.GetBytes(flow.State))
            ? flow
            : throw new GoogleFlowException(GoogleFailure.StateMismatch);
    }

    private GoogleFlow Unprotect(string? cookie)
    {
        try
        {
            return string.IsNullOrEmpty(cookie)
                ? throw new GoogleFlowException(GoogleFailure.MissingFlow)
                : JsonSerializer.Deserialize<GoogleFlow>(_protector.Unprotect(cookie))!;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            throw new GoogleFlowException(GoogleFailure.MissingFlow);
        }
    }

    // A browser reads // and /\ as the start of another host.
    private static bool IsReturnPlace(string? returnTo) =>
        returnTo is ['/', ..] and not ['/', '/' or '\\', ..]
        && JsonEncodedText.Encode(returnTo, Json.Encoder).EncodedUtf8Bytes.Length <= GoogleFlow.ReturnToLength;

    private static string Secret() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
}
