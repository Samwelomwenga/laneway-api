using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Laneway.Api;

public static class BearerTokens
{
    public static IServiceCollection AddBearerTokens(this IServiceCollection services)
    {
        services.AddOptions<AuthOptions>()
            .BindConfiguration(AuthOptions.Section)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();
        services.AddSingleton(provider =>
            SigningKeys.From(provider.GetRequiredService<IOptions<AuthOptions>>().Value.SigningKeys));
        services.AddSingleton<AccessTokens>();
        services.AddSingleton<AuthMeter>();
        services.AddScoped<BearerEvents>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.ConfigureOptions<JwtBearerSetup>();

        return services;
    }

    public static void LogSigningKeys(this IServiceProvider services) =>
        services.GetRequiredService<ILoggerFactory>()
            .CreateLogger(AuthLog.Category)
            .SigningKeysLoaded(services.GetRequiredService<SigningKeys>());

    public static IApplicationBuilder RefuseFailedBearerTokens(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.Request.Headers.Authorization.Count > 0
                && context.User.Identity?.IsAuthenticated != true
                && !OwnBearerTokenAttribute.On(context))
            {
                await context.ChallengeAsync();
                return;
            }

            await next();
        });
}

public sealed class BearerEvents(
    ApplicationDbContext database,
    Actor actor,
    SigningKeys keys,
    TimeProvider time,
    ILoggerFactory loggers) : JwtBearerEvents
{
    private readonly ILogger _log = loggers.CreateLogger(AuthLog.Category);

    public override Task MessageReceived(MessageReceivedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (OwnBearerTokenAttribute.On(context.HttpContext))
        {
            context.NoResult();
        }
        else if (context.Request.Headers.Authorization.Count == 0)
        {
            context.Token = AuthCookies.ReadAccess(context.Request);
        }

        return Task.CompletedTask;
    }

    public override async Task TokenValidated(TokenValidatedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var token = (JsonWebToken)context.SecurityToken;
        if (!Guid.TryParse(token.Subject, out var userId)
            || !token.TryGetPayloadValue<string>(AccessTokens.SessionClaim, out var sid)
            || !Guid.TryParse(sid, out var sessionId))
        {
            Reject(context, AccessTokenRejection.Malformed, token.Kid);
            return;
        }

        var standing = await database.Sessions
            .Where(Session.ActiveAt(time.GetUtcNow().UtcDateTime))
            .Where(session => session.Id == sessionId && session.UserId == userId)
            .Join(database.Users, session => session.UserId, user => user.Id, (_, user) => new
            {
                AcceptedTerms = database.TermsAcceptances
                    .Where(acceptance => acceptance.UserId == user.Id)
                    .Max(acceptance => (DateOnly?)acceptance.TermsVersion),
                user.DeletionDate
            })
            .SingleOrDefaultAsync(context.HttpContext.RequestAborted);
        if (standing is null)
        {
            Reject(context, AccessTokenRejection.SessionEnded, token.Kid);
            return;
        }

        actor.Resolve(userId, sessionId, standing.AcceptedTerms, standing.DeletionDate);
    }

    public override Task AuthenticationFailed(AuthenticationFailedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        _log.AccessTokenRejected(Reason(context.Exception), KnownKid(KidOf(context.Request)));
        return Task.CompletedTask;
    }

    public override async Task Challenge(JwtBearerChallengeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.HandleResponse();
        var response = context.Response;
        response.StatusCode = StatusCodes.Status401Unauthorized;
        response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;
        await response.WriteApiResponseAsync(NotAuthenticated.Response<object>(), context.HttpContext.RequestAborted);
    }

    public override async Task Forbidden(ForbiddenContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteApiResponseAsync(NotAllowed.Response<object>(), context.HttpContext.RequestAborted);
    }

    private void Reject(TokenValidatedContext context, string reason, string? kid)
    {
        _log.AccessTokenRejected(reason, KnownKid(kid));
        context.Fail(reason);
    }

    private string? KnownKid(string? kid) => keys.Has(kid) ? kid : null;

    private static string? KidOf(HttpRequest request)
    {
        if (TokenOf(request) is not { } token)
        {
            return null;
        }

        try
        {
            return new JsonWebToken(token).Kid;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? TokenOf(HttpRequest request)
    {
        if (request.Headers.Authorization.Count == 0)
        {
            return AuthCookies.ReadAccess(request);
        }

        var header = request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        return header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? header[prefix.Length..].Trim() : null;
    }

    private static string Reason(Exception exception) => exception switch
    {
        SecurityTokenExpiredException => AccessTokenRejection.Expired,
        SecurityTokenSignatureKeyNotFoundException => AccessTokenRejection.UnknownKey,
        SecurityTokenInvalidAlgorithmException => AccessTokenRejection.InvalidAlgorithm,
        SecurityTokenInvalidSignatureException => AccessTokenRejection.InvalidSignature,
        SecurityTokenInvalidTypeException => AccessTokenRejection.InvalidType,
        SecurityTokenInvalidIssuerException => AccessTokenRejection.InvalidIssuer,
        SecurityTokenInvalidAudienceException => AccessTokenRejection.InvalidAudience,
        SecurityTokenMalformedException or ArgumentException => AccessTokenRejection.Malformed,
        _ => AccessTokenRejection.Invalid
    };
}

/// <summary>
/// The endpoint checks its own bearer token, so the access-token scheme leaves the Authorization header alone.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class OwnBearerTokenAttribute : Attribute
{
    public static bool On(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<OwnBearerTokenAttribute>() is not null;
}
