using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public interface ICopyJobService
{
    Task<ApiResponse<List<CopyJobDto>>> GetAllAsync();
    Task<ApiResponse<CopyJobDto>> GetByIdAsync(Guid id);
    Task<ApiResponse<bool>> DismissAsync(Guid id);
}

public sealed class CopyJobService : ICopyJobService
{
    private const int ListLimit = 100;

    private readonly ApplicationDbContext _context;
    private readonly Actor _actor;
    private readonly Readable _readable;

    public CopyJobService(ApplicationDbContext context, Actor actor, Readable readable)
    {
        _context = context;
        _actor = actor;
        _readable = readable;
    }

    public async Task<ApiResponse<List<CopyJobDto>>> GetAllAsync()
    {
        var jobs = await _context.CopyJobs.AsNoTracking()
            .Where(job => job.CreatedBy == _actor.Id)
            .OrderByDescending(job => job.CreatedAt)
            .ThenByDescending(job => job.Id)
            .Take(ListLimit)
            .ToListAsync();

        return ApiResponse<List<CopyJobDto>>.SuccessResponse(
            jobs.ConvertAll(CopyJobView.Of), "Copy jobs retrieved successfully");
    }

    public async Task<ApiResponse<CopyJobDto>> GetByIdAsync(Guid id)
    {
        var job = await _context.CopyJobs.AsNoTracking()
            .FirstOrDefaultAsync(found => found.Id == id && found.CreatedBy == _actor.Id);

        return job is null
            ? _readable.NotFound<CopyJobDto>(AccessTarget.CopyJob, id, _actor.Id)
            : ApiResponse<CopyJobDto>.SuccessResponse(
                CopyJobView.Of(job), "Copy job retrieved successfully", 200);
    }

    public async Task<ApiResponse<bool>> DismissAsync(Guid id)
    {
        var job = await _context.CopyJobs
            .FirstOrDefaultAsync(found => found.Id == id && found.CreatedBy == _actor.Id);

        if (job is null)
        {
            return _readable.NotFound<bool>(AccessTarget.CopyJob, id, _actor.Id);
        }

        if (job.FinishedAt is null)
        {
            return ApiResponse<bool>.ErrorResponse("This copy job hasn't finished", 409,
                [new ApiError(null, ErrorCodes.NotFinished, "Wait for this copy job to finish before dismissing it.")]);
        }

        _context.CopyJobs.Remove(job);
        await _context.SaveChangesAsync();
        return ApiResponse<bool>.SuccessResponse(true, "Copy job dismissed", 204);
    }
}
