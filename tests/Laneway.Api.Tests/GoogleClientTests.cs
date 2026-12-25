using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Laneway.Api.Tests;

public sealed class GoogleClientTests : IDisposable
{
    private static readonly GoogleFlow Flow = new(
        GoogleFlowPurpose.SignIn,
        State: "state-1",
        Nonce: "nonce-1",
        Verifier: "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk",
        ReturnTo: "/",
        ExpiresAt: DateTime.MaxValue);

    private readonly GoogleStub _google;

    private readonly ServiceProvider _services;

    private readonly GoogleClient _client;

    public GoogleClientTests()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        _google = new GoogleStub(time);
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(time);
        services.AddSingleton<AppLinks>();
        services.Configure<WebAppOptions>(options => options.BaseUrl = "https://app.laneway.example");
        services.Configure<GoogleOptions>(options =>
        {
            options.ClientId = GoogleStub.ClientId;
            options.ClientSecret = GoogleStub.ClientSecret;
        });
        services.AddGoogleClient();
        services.AddHttpClient(GoogleClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _google);
        _services = services.BuildServiceProvider();
        _client = _services.GetRequiredService<GoogleClient>();
    }

    public void Dispose()
    {
        _services.Dispose();
        _google.Dispose();
    }

    [Fact]
    public async Task The_authorize_url_asks_for_the_agreed_things_and_nothing_else()
    {
        var url = await _client.AuthorizeUrlAsync(Flow);

        Assert.Equal("https://accounts.google.com/o/oauth2/v2/auth", url.GetLeftPart(UriPartial.Path));
        Assert.Equal(
            new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["client_id"] = GoogleStub.ClientId,
                // The challenge RFC 7636's appendix B works out for this verifier.
                ["code_challenge"] = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
                ["code_challenge_method"] = "S256",
                ["nonce"] = "nonce-1",
                ["prompt"] = "select_account",
                ["redirect_uri"] = "https://app.laneway.example/api/v1/auth/google/callback",
                ["response_type"] = "code",
                ["scope"] = "openid email profile",
                ["state"] = "state-1"
            },
            new SortedDictionary<string, string>(
                QueryHelpers.ParseQuery(url.Query).ToDictionary(pair => pair.Key, pair => pair.Value.ToString()),
                StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_code_redeems_once_for_the_identity_that_consented()
    {
        var code = await ConsentAsync();

        Assert.Equal("google-sub-1", (await _client.RedeemAsync(code, Flow)).Subject);
        await AssertRefusedAsync(GoogleFailure.CodeRefused, () => _client.RedeemAsync(code, Flow));
    }

    [Fact]
    public async Task A_code_is_worthless_without_the_flows_verifier()
    {
        var code = await ConsentAsync();

        await AssertRefusedAsync(
            GoogleFailure.CodeRefused, () => _client.RedeemAsync(code, Flow with { Verifier = "another-verifier" }));
    }

    [Fact]
    public async Task A_wrong_client_secret_has_its_own_reason()
    {
        var code = await ConsentAsync();
        _google.AcceptedSecret = "rotated";

        await AssertRefusedAsync(GoogleFailure.ClientRefused, () => _client.RedeemAsync(code, Flow));
    }

    [Fact]
    public async Task Metadata_from_any_other_issuer_is_refused_and_never_kept()
    {
        _google.MetadataIssuer = "https://accounts.google.example";
        await AssertRefusedAsync(GoogleFailure.WrongMetadata, () => _client.AuthorizeUrlAsync(Flow));

        _google.MetadataIssuer = GoogleStub.Issuer;
        await _client.AuthorizeUrlAsync(Flow);
    }

    [Fact]
    public async Task An_unreachable_google_fails_the_flow_and_the_next_one_works()
    {
        _google.Unreachable = true;
        await AssertRefusedAsync(GoogleFailure.GoogleUnavailable, () => _client.AuthorizeUrlAsync(Flow));

        _google.Unreachable = false;
        var code = await ConsentAsync();
        _google.Unreachable = true;
        await AssertRefusedAsync(GoogleFailure.GoogleUnavailable, () => _client.RedeemAsync(code, Flow));
    }

    [Fact]
    public async Task A_key_google_just_rotated_in_fails_one_flow_and_then_works()
    {
        await _client.RedeemAsync(await ConsentAsync(), Flow);
        using var rsa = RSA.Create(2048);
        _google.SigningKey = new RsaSecurityKey(rsa) { KeyId = "google-key-2" };

        var code = await ConsentAsync();
        await AssertRefusedAsync(GoogleFailure.UnknownKey, () => _client.RedeemAsync(code, Flow));

        Assert.Equal("google-sub-1", (await RedeemOnceRefreshedAsync()).Subject);
    }

    // ConfigurationManager refetches the keys in the background.
    private async Task<GoogleIdentity> RedeemOnceRefreshedAsync()
    {
        for (var attempt = 0; attempt < 250; attempt++)
        {
            try
            {
                return await _client.RedeemAsync(await ConsentAsync(), Flow);
            }
            catch (GoogleFlowException exception) when (exception.Failure == GoogleFailure.UnknownKey)
            {
                await Task.Delay(20);
            }
        }

        throw new TimeoutException("The client didn't pick up Google's new key within 5 seconds.");
    }

    private async Task<string> ConsentAsync() => _google.IssueCode(await _client.AuthorizeUrlAsync(Flow), "google-sub-1");

    private static async Task AssertRefusedAsync(GoogleFailure failure, Func<Task> act) =>
        Assert.Equal(failure, (await Assert.ThrowsAsync<GoogleFlowException>(act)).Failure);
}
