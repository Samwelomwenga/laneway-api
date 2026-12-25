using Microsoft.Extensions.Options;

namespace Laneway.Api;

public static class GoogleSetup
{
    public static IServiceCollection AddGoogleSignIn(this IServiceCollection services)
    {
        services.AddOptions<GoogleOptions>().BindConfiguration(GoogleOptions.Section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<GoogleOptions>, GoogleOptionsValidator>();
        services.AddSingleton<GoogleFlowCookies>();
        services.AddSingleton<GoogleSignUpTickets>();
        services.AddScoped<GoogleSignIn>();
        services.AddScoped<GoogleSignUp>();
        return services.AddGoogleClient();
    }

    public static IServiceCollection AddGoogleClient(this IServiceCollection services)
    {
        services.AddHttpClient(GoogleClient.HttpClientName, client => client.Timeout = GoogleClient.Timeout)
            .RemoveAllLoggers();
        return services.AddSingleton<GoogleClient>();
    }
}
