using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Laneway.Api;

public sealed record GoogleIdentity(string Subject);

public static class GoogleIdTokens
{
    public const string Issuer = "https://accounts.google.com";

    public const string Algorithm = SecurityAlgorithms.RsaSha256;

    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    private static readonly JsonWebTokenHandler Handler = new();

    public static async Task<GoogleIdentity> CheckAsync(
        string? idToken, IEnumerable<SecurityKey> keys, string clientId, string nonce, DateTime now)
    {
        var token = Parse(idToken);

        // IdentityModel reports a disallowed algorithm as a signature failure.
        if (token.Alg != Algorithm)
        {
            throw new GoogleFlowException(GoogleFailure.InvalidAlgorithm);
        }

        var result = await Handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = Issuer,
            ValidAudience = clientId,
            IssuerSigningKeys = keys,
            TryAllIssuerSigningKeys = false,
            ValidAlgorithms = [Algorithm],
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            // IdentityModel checks lifetime against DateTime.UtcNow, which a test clock can't move.
            LifetimeValidator = (_, expires, _, _) => expires?.ToUniversalTime() + ClockSkew > now
        });
        if (!result.IsValid)
        {
            throw new GoogleFlowException(Reason(result.Exception));
        }

        if (!token.TryGetPayloadValue<string>(JwtRegisteredClaimNames.Nonce, out var tokenNonce) || tokenNonce != nonce)
        {
            throw new GoogleFlowException(GoogleFailure.NonceMismatch);
        }

        return string.IsNullOrEmpty(token.Subject)
            ? throw new GoogleFlowException(GoogleFailure.MalformedIdToken)
            : new GoogleIdentity(token.Subject);
    }

    private static JsonWebToken Parse(string? idToken)
    {
        try
        {
            return new JsonWebToken(idToken);
        }
        catch (ArgumentException)
        {
            throw new GoogleFlowException(GoogleFailure.MalformedIdToken);
        }
    }

    private static GoogleFailure Reason(Exception exception) => exception switch
    {
        SecurityTokenSignatureKeyNotFoundException => GoogleFailure.UnknownKey,
        SecurityTokenInvalidSignatureException => GoogleFailure.InvalidSignature,
        SecurityTokenInvalidIssuerException => GoogleFailure.InvalidIssuer,
        SecurityTokenInvalidAudienceException => GoogleFailure.InvalidAudience,
        SecurityTokenInvalidLifetimeException => GoogleFailure.ExpiredIdToken,
        _ => GoogleFailure.MalformedIdToken
    };
}
