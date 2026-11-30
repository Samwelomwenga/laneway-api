using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit;

namespace Laneway.Api.Tests;

public class MessageStartupTests
{
    [Theory]
    [InlineData("Brevo:ApiKey", "BREVO__APIKEY")]
    [InlineData("Brevo:SenderEmail", "BREVO__SENDEREMAIL")]
    [InlineData("Brevo:WebhookSigningKey", "BREVO__WEBHOOKSIGNINGKEY")]
    public void A_missing_brevo_setting_stops_the_app_at_startup(string setting, string variable)
    {
        var thrown = StartWith(setting, string.Empty);

        Assert.Contains(variable, thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_webhook_signing_key_under_32_bytes_stops_the_app_at_startup()
    {
        var thrown = StartWith("Brevo:WebhookSigningKey", new string('k', 31));

        Assert.Contains("BREVO__WEBHOOKSIGNINGKEY is 31 bytes", thrown.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://app.laneway.example/")]
    [InlineData("https://app.laneway.example/app")]
    [InlineData("")]
    public void A_bad_web_app_base_url_stops_the_app_at_startup(string baseUrl)
    {
        var thrown = StartWith("WebApp:BaseUrl", baseUrl);

        Assert.Contains("WEBAPP__BASEURL", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_web_app_base_url_outside_the_cors_list_starts()
    {
        using var factory = new ApiFactory("Host=localhost;Database=never_opened");
        using var started = With(factory, "WebApp:BaseUrl", "https://elsewhere.laneway.example");

        using var client = started.CreateClient();
    }

    private static OptionsValidationException StartWith(string setting, string value)
    {
        using var factory = new ApiFactory("Host=localhost;Database=never_opened");
        using var broken = With(factory, setting, value);

        return Assert.Throws<OptionsValidationException>(() => broken.CreateClient());
    }

    private static WebApplicationFactory<Program> With(ApiFactory factory, string setting, string value) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(
            (_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [setting] = value
            })));
}
