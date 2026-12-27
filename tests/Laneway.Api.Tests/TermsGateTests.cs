using System.Net;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Laneway.Api.Tests;

public class TermsGateTests : ApiTests
{
    private static readonly DateOnly OldTerms = new(2026, 12, 22);

    public TermsGateTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Only_the_allow_list_takes_a_request_from_a_user_on_old_terms()
    {
        var routes = SignedInRoute.All(Services);
        var passed = new List<string>();
        await foreach (var (route, userId) in WithinPasswordCheckLimitAsync(
            routes, userId => SetAcceptedTermsAsync(OldTerms, userId)))
        {
            using var response = await SendWithTokenAsync(
                route.HttpMethod, route.Filled(), await StartSessionAsync(userId), headers: BrowserHeaders());
            Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
            if (response.StatusCode != HttpStatusCode.Forbidden)
            {
                passed.Add(route.ToString());
                continue;
            }

            var envelope = await response.ReadEnvelope<TermsNotAcceptedDto>();
            Assert.Equal(ErrorCodes.TermsNotAccepted, Assert.Single(envelope.Errors!).Code);
            Assert.Equal(new DateOnly(2026, 12, 23), envelope.Data!.TermsVersion);
            Assert.Equal(OldTerms, envelope.Data.AcceptedTermsVersion);
        }

        Assert.True(routes.Count > 50, $"Only {routes.Count} routes were found.");
        Assert.Equal(
            [
                "GET /api/v1/auth/deletion-preview",
                "GET /api/v1/data-export",
                "GET /api/v1/profile",
                "POST /api/v1/auth/cancel-deletion",
                "POST /api/v1/auth/delete-user",
                "POST /api/v1/auth/google/confirm",
                "POST /api/v1/auth/sign-out",
                "POST /api/v1/auth/sign-out-everywhere",
                "POST /api/v1/data-export",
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
        var envelope = await response.ReadEnvelope<TermsNotAcceptedDto>();
        Assert.Equal(ErrorCodes.TermsNotAccepted, Assert.Single(envelope.Errors!).Code);
        Assert.Null(envelope.Data!.AcceptedTermsVersion);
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
            (new DateOnly(2026, 12, 23), new DateOnly(2026, 12, 29), now),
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

    private Task SetAcceptedTermsAsync(DateOnly version, Guid? userId = null) =>
        FromDatabaseAsync(database => database.TermsAcceptances
            .Where(a => a.UserId == (userId ?? ActorId))
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.TermsVersion, version)));

    private Task<List<TermsAcceptance>> AcceptancesAsync() =>
        FromDatabaseAsync(database => database.TermsAcceptances
            .Where(a => a.UserId == ActorId)
            .OrderBy(a => a.AcceptedAt)
            .ToListAsync());
}
