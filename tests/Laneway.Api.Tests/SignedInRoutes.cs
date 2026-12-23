using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Laneway.Api.Tests;

public sealed partial record SignedInRoute(string Method, string Template)
{
    public static List<SignedInRoute> All(IServiceProvider services) =>
        services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(method => new SignedInRoute(method, "/" + endpoint.RoutePattern.RawText!.TrimStart('/'))))
            .Distinct()
            .ToList();

    public HttpMethod HttpMethod => new(Method);

    public string Filled() => Parameter().Replace(Template, Guid.NewGuid().ToString());

    public override string ToString() => $"{Method} {Template}";

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parameter();
}
