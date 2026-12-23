using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Laneway.Api.Tests;

public partial class TermsGateTests : ApiTests
{
    private static readonly DateOnly OldTerms = new(2026, 12, 22);

    public TermsGateTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Only_the_allow_list_takes_a_request_from_a_user_on_old_terms()
    {
        await SetAcceptedTermsAsync(OldTerms);
        var routes = SignedInRoutes();
        var passed = new List<string>();
        foreach (var route in routes)
        {
            using var response = await SendWithTokenAsync(
                new HttpMethod(route.Method), Filled(route.Template), await StartSessionAsync(ActorId));
            if (response.StatusCode != HttpStatusCode.Forbidden)
            {
                passed.Add(route.ToString());
                continue;
            }

            var envelope = await response.ReadEnvelope<TermsNotAcceptedDto>();
            Assert.Equal(ErrorCodes.TermsNotAccepted, Assert.Single(envelope.Errors!).Code);
            Assert.Equal(new DateOnly(2026, 12, 23), envelope.Data!.TermsVersion);
        }

        Assert.True(routes.Count > 50, $"Only {routes.Count} routes were found.");
        Assert.Equal(
            [
                "GET /api/v1/profile",
                "POST /api/v1/auth/delete-user",
                "POST /api/v1/auth/sign-out",
                "POST /api/v1/auth/sign-out-everywhere",
                "POST /api/v1/terms/acceptances"
            ],
            passed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_user_who_never_accepted_any_terms_is_gated()
    {
        await FromDatabaseAsync(database =>
            database.TermsAcceptances.Where(a => a.UserId == ActorId).ExecuteDeleteAsync());

        using var response = await GetAsync("/api/v1/workspaces");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ErrorCodes.TermsNotAccepted, Assert.Single(await response.ReadErrors()).Code);
        Assert.True(await FromDatabaseAsync(database => database.Users.AnyAsync(user => user.Id == ActorId)));
    }

    [Fact]
    public async Task Accepting_the_current_terms_records_it_and_opens_the_gate()
    {
        await SetAcceptedTermsAsync(OldTerms);
        Time.Advance(TimeSpan.FromMinutes(1));
        var now = StoredNow();

        using var accept = await PostAsync("/api/v1/terms/acceptances", new { termsVersion = "2026-12-23" });

        Assert.Equal(HttpStatusCode.NoContent, accept.StatusCode);
        var latest = (await AcceptancesAsync())[^1];
        Assert.Equal(
            (new DateOnly(2026, 12, 23), new DateOnly(2026, 12, 23), now),
            (latest.TermsVersion, latest.PrivacyPolicyVersion, latest.AcceptedAt));
        using var after = await GetAsync("/api/v1/workspaces");
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task Accepting_old_terms_is_staleTerms_and_leaves_the_gate_shut()
    {
        await SetAcceptedTermsAsync(OldTerms);
        var before = await AcceptancesAsync();

        using var accept = await PostAsync("/api/v1/terms/acceptances", new { termsVersion = "2026-12-22" });

        Assert.Equal(HttpStatusCode.BadRequest, accept.StatusCode);
        var error = Assert.Single(await accept.ReadErrors());
        Assert.Equal(("termsVersion", ErrorCodes.StaleTerms), (error.Field, error.Code));
        Assert.Equal(before.Count, (await AcceptancesAsync()).Count);
        using var after = await GetAsync("/api/v1/workspaces");
        Assert.Equal(HttpStatusCode.Forbidden, after.StatusCode);
    }

    private Task SetAcceptedTermsAsync(DateOnly version) =>
        FromDatabaseAsync(database => database.TermsAcceptances
            .Where(a => a.UserId == ActorId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.TermsVersion, version)));

    private Task<List<TermsAcceptance>> AcceptancesAsync() =>
        FromDatabaseAsync(database => database.TermsAcceptances
            .Where(a => a.UserId == ActorId)
            .OrderBy(a => a.AcceptedAt)
            .ToListAsync());

    private List<Route> SignedInRoutes() =>
        Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(method => new Route(method, "/" + endpoint.RoutePattern.RawText!.TrimStart('/'))))
            .Distinct()
            .ToList();

    private static string Filled(string template) => Parameter().Replace(template, Guid.NewGuid().ToString());

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex Parameter();

    private sealed record Route(string Method, string Template)
    {
        public override string ToString() => $"{Method} {Template}";
    }
}
