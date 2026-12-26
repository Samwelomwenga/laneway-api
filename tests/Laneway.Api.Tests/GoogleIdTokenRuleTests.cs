using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleIdTokenRuleTests
{
    private const string Nonce = "nonce-1";

    private static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task A_token_google_signed_for_this_flow_names_its_subject()
    {
        var identity = await CheckAsync(GoogleStub.IdToken(Now, "google-sub-1", Nonce));

        Assert.Equal("google-sub-1", identity.Subject);
    }

    [Fact]
    public async Task A_token_carries_what_google_says_about_the_email()
    {
        var workspace = await CheckAsync(GoogleStub.IdToken(
            Now, "google-sub-1", Nonce, profile: new GoogleProfile("Ana@Weavers.example", HostedDomain: "weavers.example")));
        var unverified = await CheckAsync(GoogleStub.IdToken(
            Now, "google-sub-1", Nonce, profile: new GoogleProfile("ana@gmail.com", EmailVerified: false)));

        Assert.Equal(new GoogleIdentity("google-sub-1", "ana@weavers.example", true, "weavers.example", GoogleStub.GivenName), workspace);
        Assert.Equal(new GoogleIdentity("google-sub-1", "ana@gmail.com", false, null, GoogleStub.GivenName), unverified);
    }

    [Fact]
    public async Task A_token_carries_the_names_and_the_photo()
    {
        var identity = await CheckAsync(GoogleStub.IdToken(
            Now,
            "google-sub-1",
            Nonce,
            profile: new GoogleProfile(
                "ana@gmail.com", FamilyName: "Waweru", Picture: "https://lh3.googleusercontent.com/a/ana=s96-c")));

        Assert.Equal(
            ("Anastasia", "Waweru", "https://lh3.googleusercontent.com/a/ana=s96-c"),
            (identity.GivenName, identity.FamilyName, identity.Picture));
    }

    [Theory]
    [InlineData("https://accounts.google.example")]
    [InlineData("accounts.google.com")]
    public async Task Any_issuer_but_the_pinned_one_is_refused(string issuer) =>
        await AssertRefusedAsync(
            GoogleFailure.InvalidIssuer, GoogleStub.IdToken(Now, "google-sub-1", Nonce, issuer: issuer));

    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha512)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha256)]
    public async Task Any_algorithm_but_rs256_is_refused_even_with_googles_key(string algorithm) =>
        await AssertRefusedAsync(
            GoogleFailure.InvalidAlgorithm,
            GoogleStub.IdToken(Now, "google-sub-1", Nonce, signing: new SigningCredentials(GoogleStub.Key, algorithm)));

    [Fact]
    public async Task A_token_signed_with_the_public_key_as_a_shared_secret_is_refused()
    {
        var secret = new SymmetricSecurityKey(GoogleStub.Key.Rsa.ExportSubjectPublicKeyInfo())
        {
            KeyId = GoogleStub.Key.KeyId
        };

        await AssertRefusedAsync(
            GoogleFailure.InvalidAlgorithm,
            GoogleStub.IdToken(
                Now, "google-sub-1", Nonce, signing: new SigningCredentials(secret, SecurityAlgorithms.HmacSha256)));
    }

    [Fact]
    public async Task A_token_signed_by_someone_else_is_refused()
    {
        using var rsa = RSA.Create(2048);
        var stranger = new RsaSecurityKey(rsa) { KeyId = GoogleStub.Key.KeyId };

        await AssertRefusedAsync(
            GoogleFailure.InvalidSignature,
            GoogleStub.IdToken(
                Now, "google-sub-1", Nonce, signing: new SigningCredentials(stranger, SecurityAlgorithms.RsaSha256)));
    }

    [Fact]
    public async Task A_token_for_another_client_is_refused() =>
        await AssertRefusedAsync(
            GoogleFailure.InvalidAudience,
            GoogleStub.IdToken(Now, "google-sub-1", Nonce, audience: "laneway-dev.apps.googleusercontent.com"));

    [Fact]
    public async Task An_expired_token_is_refused() =>
        await AssertRefusedAsync(
            GoogleFailure.ExpiredIdToken, GoogleStub.IdToken(Now - TimeSpan.FromHours(2), "google-sub-1", Nonce));

    [Fact]
    public async Task A_token_from_another_flow_is_refused() =>
        await AssertRefusedAsync(
            GoogleFailure.NonceMismatch, GoogleStub.IdToken(Now, "google-sub-1", "another-nonce"));

    [Theory]
    [InlineData("not a token")]
    [InlineData("")]
    public async Task Text_that_is_no_token_is_refused(string text) =>
        await AssertRefusedAsync(GoogleFailure.MalformedIdToken, text);

    [Fact]
    public async Task A_token_with_no_subject_is_refused() =>
        await AssertRefusedAsync(GoogleFailure.MalformedIdToken, GoogleStub.IdToken(Now, string.Empty, Nonce));

    private static Task<GoogleIdentity> CheckAsync(string token) =>
        GoogleIdTokens.CheckAsync(token, [GoogleStub.Key], GoogleStub.ClientId, Nonce, Now);

    private static async Task AssertRefusedAsync(GoogleFailure failure, string token)
    {
        var thrown = await Assert.ThrowsAsync<GoogleFlowException>(() => CheckAsync(token));

        Assert.Equal(failure, thrown.Failure);
    }
}
