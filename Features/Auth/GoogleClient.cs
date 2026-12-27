using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.Configuration;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Laneway.Api;

public sealed class GoogleClient
{
    public const string HttpClientName = "Google";

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // Google rotates its signing keys, and tells callers to cache them for about 6 hours.
    private static readonly TimeSpan MetadataAge = TimeSpan.FromHours(1);

    private const string MetadataUrl = GoogleIdTokens.Issuer + "/.well-known/openid-configuration";

    private readonly IHttpClientFactory _clients;

    private readonly GoogleOptions _options;

    private readonly string _callbackUrl;

    private readonly TimeProvider _time;

    private readonly ConfigurationManager<OpenIdConnectConfiguration> _metadata;

    public GoogleClient(IHttpClientFactory clients, IOptions<GoogleOptions> options, AppLinks links, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(links);

        _clients = clients;
        _options = options.Value;
        _callbackUrl = links.To(GoogleAuthController.CallbackPath).AbsoluteUri;
        _time = time;
        _metadata = new ConfigurationManager<OpenIdConnectConfiguration>(
            MetadataUrl,
            new OpenIdConnectConfigurationRetriever(),
            new GoogleDocuments(clients),
            new GoogleMetadataValidator())
        {
            AutomaticRefreshInterval = MetadataAge
        };
    }

    public async Task<Uri> AuthorizeUrlAsync(GoogleFlow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);

        var metadata = await MetadataAsync();
        return new Uri(QueryHelpers.AddQueryString(
            metadata.AuthorizationEndpoint,
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["client_id"] = _options.ClientId,
                ["redirect_uri"] = _callbackUrl,
                ["response_type"] = "code",
                ["scope"] = "openid email profile",
                ["prompt"] = "select_account",
                ["state"] = flow.State,
                ["nonce"] = flow.Nonce,
                ["code_challenge"] = flow.Challenge(),
                ["code_challenge_method"] = "S256"
            }));
    }

    public async Task<GoogleIdentity> RedeemAsync(string code, GoogleFlow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);

        var metadata = await MetadataAsync();
        var idToken = await ExchangeAsync(new Uri(metadata.TokenEndpoint), code, flow.Verifier);
        try
        {
            return await GoogleIdTokens.CheckAsync(
                idToken, metadata.SigningKeys, _options.ClientId, flow.Nonce, _time.GetUtcNow().UtcDateTime);
        }
        catch (GoogleFlowException exception) when (exception.Failure == GoogleFailure.UnknownKey)
        {
            _metadata.RequestRefresh();
            throw;
        }
    }

    private async Task<string?> ExchangeAsync(Uri tokenEndpoint, string code, string verifier)
    {
        using var client = _clients.CreateClient(HttpClientName);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = _callbackUrl,
            ["client_id"] = _options.ClientId,
            ["client_secret"] = _options.ClientSecret,
            ["code_verifier"] = verifier
        });
        try
        {
            using var response = await client.PostAsync(tokenEndpoint, form);
            if (!response.IsSuccessStatusCode)
            {
                throw new GoogleFlowException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => GoogleFailure.ClientRefused,
                    HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError =>
                        GoogleFailure.GoogleUnavailable,
                    _ => GoogleFailure.CodeRefused
                });
            }

            return (await response.Content.ReadFromJsonAsync<TokenReply>())?.IdToken;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            throw new GoogleFlowException(GoogleFailure.GoogleUnavailable);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw new GoogleFlowException(GoogleFailure.MalformedIdToken);
        }
    }

    // ConfigurationManager wraps every failed fetch in an InvalidOperationException, a refused issuer included.
    private async Task<OpenIdConnectConfiguration> MetadataAsync()
    {
        try
        {
            return await _metadata.GetConfigurationAsync();
        }
        catch (InvalidOperationException exception)
        {
            throw new GoogleFlowException(exception.InnerException is InvalidConfigurationException
                ? GoogleFailure.WrongMetadata
                : GoogleFailure.GoogleUnavailable);
        }
    }

    private sealed record TokenReply([property: JsonPropertyName("id_token")] string? IdToken);
}

internal sealed class GoogleDocuments(IHttpClientFactory clients) : IDocumentRetriever
{
    public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
    {
        using var client = clients.CreateClient(GoogleClient.HttpClientName);
        return await new HttpDocumentRetriever(client).GetDocumentAsync(address, cancel);
    }
}

internal sealed class GoogleMetadataValidator : IConfigurationValidator<OpenIdConnectConfiguration>
{
    public ConfigurationValidationResult Validate(OpenIdConnectConfiguration configuration) =>
        configuration.Issuer != GoogleIdTokens.Issuer
            ? Refused("Google's metadata names another issuer.")
            : string.IsNullOrEmpty(configuration.AuthorizationEndpoint)
                || string.IsNullOrEmpty(configuration.TokenEndpoint)
                || configuration.SigningKeys.Count == 0
                ? Refused("Google's metadata has no endpoints or no keys.")
                : new ConfigurationValidationResult { Succeeded = true };

    private static ConfigurationValidationResult Refused(string message) =>
        new() { Succeeded = false, ErrorMessage = message };
}
