namespace Laneway.Api;

public interface ITermsService
{
    Task<ApiResponse<bool>> AcceptAsync(DateOnly termsVersion);
}

public sealed class TermsService(ApplicationDbContext database, Actor actor, TimeProvider time) : ITermsService
{
    public async Task<ApiResponse<bool>> AcceptAsync(DateOnly termsVersion)
    {
        database.TermsAcceptances.Add(TermsAcceptance.Of(actor.Id, termsVersion, time.GetUtcNow().UtcDateTime));
        await database.SaveChangesAsync();
        return ApiResponse<bool>.SuccessResponse(true, "Terms accepted", StatusCodes.Status204NoContent);
    }
}
