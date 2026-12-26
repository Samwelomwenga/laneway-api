using Microsoft.AspNetCore.Authorization;

namespace Laneway.Api;

[AttributeUsage(AttributeTargets.Method)]
public sealed class OpenWhilePendingDeletionAttribute : Attribute;

public static class DeletionGate
{
    private const string CancelFirst = "This account is pending deletion. Cancel the deletion to keep using Laneway.";

    public static IApplicationBuilder UseDeletionGate(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var actor = context.RequestServices.GetRequiredService<Actor>();
            if (actor.DeletionDate is not { } deletionDate || Open(context))
            {
                await next(context);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteApiResponseAsync(
                new ApiResponse<PendingDeletionDto>
                {
                    Message = CancelFirst,
                    StatusCode = StatusCodes.Status403Forbidden,
                    Data = new PendingDeletionDto(deletionDate),
                    Errors = [new ApiError(null, ErrorCodes.PendingDeletion, CancelFirst)]
                },
                context.RequestAborted);
        });

    private static bool Open(HttpContext context) =>
        context.GetEndpoint()?.Metadata is not { } metadata
        || metadata.GetMetadata<IAllowAnonymous>() is not null
        || metadata.GetMetadata<OpenWhilePendingDeletionAttribute>() is not null;
}
