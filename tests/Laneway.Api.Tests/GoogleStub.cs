using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Laneway.Api.Tests;

internal sealed class GoogleStub(TimeProvider time) : HttpMessageHandler
{
    public const string ClientId = "laneway-test.apps.googleusercontent.com";

    public const string ClientSecret = "google-client-secret-for-tests";

    public const string Issuer = "https://accounts.google.com";

    public const string Email = "ana.at.google@gmail.com";

    public const string GivenName = "Anastasia";

    public static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "google-key-1" };

    private static readonly JsonWebTokenHandler Handler = new() { SetDefaultTimesOnTokenCreation = false };

    private readonly ConcurrentDictionary<string, Consent> _codes = new(StringComparer.Ordinal);

    private readonly ConcurrentQueue<Uri> _requests = new();

    public IReadOnlyList<Uri> Requests => [.. _requests];

    public bool Unreachable { get; set; }

    public string MetadataIssuer { get; set; } = Issuer;

    public RsaSecurityKey SigningKey { get; set; } = Key;

    public string AcceptedSecret { get; set; } = ClientSecret;

    public string IssueCode(Uri authorizeUrl, string subject, GoogleProfile? profile = null)
    {
        ArgumentNullException.ThrowIfNull(authorizeUrl);

        var query = QueryHelpers.ParseQuery(authorizeUrl.Query);
        var code = $"code-{Guid.NewGuid():n}";
        _codes[code] = new Consent(
            subject,
            profile ?? GoogleProfile.Default,
            query["nonce"].ToString(),
            query["code_challenge"].ToString(),
            query["redirect_uri"].ToString());
        return code;
    }

    public static string IdToken(
        DateTime now,
        string subject,
        string nonce,
        string issuer = Issuer,
        string audience = ClientId,
        SigningCredentials? signing = null,
        GoogleProfile? profile = null)
    {
        profile ??= GoogleProfile.Default;
        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["sub"] = subject,
            ["nonce"] = nonce,
            ["email"] = profile.Email,
            ["email_verified"] = profile.EmailVerified,
            ["given_name"] = GivenName
        };
        if (profile.HostedDomain is { } hostedDomain)
        {
            claims["hd"] = hostedDomain;
        }

        if (profile.FamilyName is { } familyName)
        {
            claims["family_name"] = familyName;
        }

        if (profile.Picture is { } picture)
        {
            claims["picture"] = picture;
        }

        return Handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = now,
            Expires = now + TimeSpan.FromHours(1),
            SigningCredentials = signing ?? new SigningCredentials(Key, SecurityAlgorithms.RsaSha256),
            Claims = claims
        });
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        _requests.Enqueue(request.RequestUri!);
        if (Unreachable)
        {
            throw new HttpRequestException("Google is unreachable.");
        }

        return request.RequestUri!.AbsoluteUri switch
        {
            "https://accounts.google.com/.well-known/openid-configuration" => Json(new
            {
                issuer = MetadataIssuer,
                authorization_endpoint = "https://accounts.google.com/o/oauth2/v2/auth",
                token_endpoint = "https://oauth2.googleapis.com/token",
                jwks_uri = "https://www.googleapis.com/oauth2/v3/certs"
            }),
            "https://www.googleapis.com/oauth2/v3/certs" => Json(new { keys = new[] { PublicKey() } }),
            "https://oauth2.googleapis.com/token" => Exchange(
                QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken))
                    .ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.Ordinal)),
            var other => throw new InvalidOperationException($"Nothing stubs {other}.")
        };
    }

    private HttpResponseMessage Exchange(Dictionary<string, string> form)
    {
        if (form["client_id"] != ClientId || form["client_secret"] != AcceptedSecret)
        {
            return Json(new { error = "invalid_client" }, HttpStatusCode.Unauthorized);
        }

        var redeemed = _codes.TryRemove(form["code"], out var consent)
            && form["grant_type"] == "authorization_code"
            && form["redirect_uri"] == consent.RedirectUri
            && Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]))) == consent.Challenge;
        return redeemed
            ? Json(new
            {
                access_token = "google-access-token",
                id_token = IdToken(
                    time.GetUtcNow().UtcDateTime,
                    consent!.Subject,
                    consent.Nonce,
                    signing: new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
                    profile: consent.Profile)
            })
            : Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
    }

    private object PublicKey()
    {
        var parameters = SigningKey.Rsa.ExportParameters(includePrivateParameters: false);
        return new
        {
            kty = "RSA",
            use = "sig",
            alg = "RS256",
            kid = SigningKey.KeyId,
            n = Base64UrlEncoder.Encode(parameters.Modulus),
            e = Base64UrlEncoder.Encode(parameters.Exponent)
        };
    }

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };
}

internal sealed record GoogleProfile(
    string Email,
    bool EmailVerified = true,
    string? HostedDomain = null,
    string? FamilyName = null,
    string? Picture = null)
{
    public static readonly GoogleProfile Default = new(GoogleStub.Email);
}

internal sealed record Consent(
    string Subject, GoogleProfile Profile, string Nonce, string Challenge, string RedirectUri);
