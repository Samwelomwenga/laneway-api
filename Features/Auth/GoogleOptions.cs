using Microsoft.Extensions.Options;

namespace Laneway.Api;

public sealed class GoogleOptions
{
    public const string Section = "Google";

    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
}

public sealed class GoogleOptionsValidator : IValidateOptions<GoogleOptions>
{
    public ValidateOptionsResult Validate(string? name, GoogleOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var problems = new[]
            {
                ("GOOGLE__CLIENTID", options.ClientId),
                ("GOOGLE__CLIENTSECRET", options.ClientSecret)
            }
            .Where(setting => string.IsNullOrWhiteSpace(setting.Item2))
            .Select(setting =>
                $"{setting.Item1} is missing. Run the app through `doppler run --` or set the {setting.Item1} environment variable.")
            .ToList();

        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }
}
