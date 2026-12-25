using Microsoft.AspNetCore.Authorization;

namespace Laneway.Api;

[AttributeUsage(AttributeTargets.Method)]
public sealed class OpenBeforeTermsAcceptedAttribute : Attribute;

public static class TermsGate
{
    private const string AcceptFirst = "The terms changed. Accept the current terms to keep using Laneway.";

    public static IApplicationBuilder UseTermsGate(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var actor = context.RequestServices.GetRequiredService<Actor>();
            if (!actor.IsResolved || actor.AcceptedTerms >= LegalVersions.Terms || Exempt(context))
            {
                await next(context);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteApiResponseAsync(
                new ApiResponse<TermsNotAcceptedDto>
                {
                    Message = AcceptFirst,
                    StatusCode = StatusCodes.Status403Forbidden,
                    Data = new TermsNotAcceptedDto(LegalVersions.Terms, actor.AcceptedTerms),
                    Errors = [new ApiError(null, ErrorCodes.TermsNotAccepted, AcceptFirst)]
                },
                context.RequestAborted);
        });

    private static bool Exempt(HttpContext context) =>
        context.GetEndpoint()?.Metadata is not { } metadata
        || metadata.GetMetadata<IAllowAnonymous>() is not null
        || metadata.GetMetadata<OpenBeforeTermsAcceptedAttribute>() is not null;
}
