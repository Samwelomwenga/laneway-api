using Microsoft.Extensions.Options;

namespace Laneway.Api;

public sealed class WebAppOptions
{
    public const string Section = "WebApp";

    public string BaseUrl { get; set; } = string.Empty;
}

public sealed class WebAppOptionsValidator(IHostEnvironment environment) : IValidateOptions<WebAppOptions>
{
    public ValidateOptionsResult Validate(string? name, WebAppOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return CorsOriginsValidator.IsAllowedOrigin(options.BaseUrl, environment)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"WEBAPP__BASEURL '{options.BaseUrl}' must be an exact https origin, such as https://app.laneway.example, or, in Development only, an http loopback origin, such as http://localhost:3000.");
    }
}
