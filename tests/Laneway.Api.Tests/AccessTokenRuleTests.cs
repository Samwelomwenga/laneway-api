using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Laneway.Api.Tests;

public class AccessTokenRuleTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static readonly byte[] Key = Convert.FromBase64String(ApiFactory.SigningKey);

    [Fact]
    public async Task A_token_shaped_like_an_issued_one_passes()
    {
        Assert.True((await ValidateAsync(Forge())).IsValid);
    }

    [Fact]
    public async Task A_token_with_the_wrong_typ_fails()
    {
        Assert.False((await ValidateAsync(Forge(type: "JWT"))).IsValid);
    }

    [Fact]
    public async Task An_unsigned_token_fails()
    {
        Assert.False((await ValidateAsync(Unsigned(Forge()))).IsValid);
    }

    private static Task<TokenValidationResult> ValidateAsync(string token)
    {
        var signingKeys = new List<SigningKeyOptions> { new() { Id = ApiFactory.SigningKeyId, Key = ApiFactory.SigningKey } };
        var auth = new AuthOptions { Issuer = ApiFactory.Issuer, Audience = ApiFactory.Audience, SigningKeys = signingKeys };
        var options = new JwtBearerOptions();
        new JwtBearerSetup(Options.Create(auth), SigningKeys.From(signingKeys), new FakeTimeProvider(Now))
            .Configure(JwtBearerDefaults.AuthenticationScheme, options);

        return new JsonWebTokenHandler().ValidateTokenAsync(token, options.TokenValidationParameters);
    }

    private static string Forge(string type = AccessTokens.TokenType) =>
        new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = ApiFactory.Issuer,
            Audience = ApiFactory.Audience,
            IssuedAt = Now,
            Expires = Now.AddMinutes(15),
            TokenType = type,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Key) { KeyId = ApiFactory.SigningKeyId }, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["sub"] = Guid.NewGuid().ToString(),
                ["sid"] = Guid.NewGuid().ToString()
            }
        });

    private static string Unsigned(string token)
    {
        var header = Base64UrlEncoder.Encode(
            $$"""{"alg":"none","typ":"{{AccessTokens.TokenType}}","kid":"{{ApiFactory.SigningKeyId}}"}""");
        return $"{header}.{token.Split('.')[1]}.";
    }
}
