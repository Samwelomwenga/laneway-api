using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/copy-jobs")]
public class CopyJobsController : ApiControllerBase
{
    private readonly ICopyJobService _copyJobService;

    public CopyJobsController(ICopyJobService copyJobService)
    {
        _copyJobService = copyJobService;
    }

    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<CopyJobDto>>>> GetCopyJobs()
    {
        var response = await _copyJobService.GetAllAsync();
        return ToActionResult(response);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ApiResponse<CopyJobDto>>> GetCopyJob(Guid id)
    {
        var response = await _copyJobService.GetByIdAsync(id);
        return ToActionResult(response);
    }

    [HttpDelete("{id}")]
    public async Task<ActionResult<ApiResponse<bool>>> DismissCopyJob(Guid id)
    {
        var response = await _copyJobService.DismissAsync(id);
        return ToActionResult(response);
    }
}
