using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Xunit;

namespace Laneway.Api.Tests;

public class GoogleStartupTests
{
    [Theory]
    [InlineData("Google:ClientId", "GOOGLE__CLIENTID")]
    [InlineData("Google:ClientSecret", "GOOGLE__CLIENTSECRET")]
    public void A_missing_google_setting_stops_the_app_at_startup(string setting, string variable)
    {
        using var factory = new ApiFactory("Host=localhost;Database=never_opened");
        using var broken = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration(
            (_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>(StringComparer.Ordinal) { [setting] = " " })));

        var thrown = Assert.Throws<OptionsValidationException>(() => broken.CreateClient());

        Assert.Equal(
            $"{variable} is missing. Run the app through `doppler run --` or set the {variable} environment variable.",
            thrown.Message);
    }

    [Fact]
    public void The_app_starts_without_asking_google_anything()
    {
        using var factory = new ApiFactory("Host=localhost;Database=never_opened");
        factory.Google.Unreachable = true;

        using var client = factory.CreateClient();

        Assert.Empty(factory.Google.Requests);
    }
}
