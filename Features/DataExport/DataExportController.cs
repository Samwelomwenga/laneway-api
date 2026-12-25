using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/data-export")]
public class DataExportController(IDataExportService exports, Actor actor) : ApiControllerBase
{
    [HttpGet]
    [OpenBeforeTermsAccepted]
    [OpenWhilePendingDeletion]
    public async Task<ActionResult<ApiResponse<DataExportStatusDto>>> Status() =>
        ToActionResult(await exports.StatusAsync(actor.Id, HttpContext.RequestAborted));

    [HttpPost]
    [CsrfChecked]
    [RateLimited(RateLimits.PasswordCheck)]
    [OpenBeforeTermsAccepted]
    [OpenWhilePendingDeletion]
    public async Task<ActionResult> Export([FromBody] DataExportDto exportDto)
    {
        var start = await exports.StartAsync(
            actor.Id, actor.SessionId, DataExportWrite.Of(exportDto), HttpContext.RequestAborted);
        if (start.Run is not { } run)
        {
            if (start.RetryAfter is { } retryAfter)
            {
                Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            }

            return ToActionResult(start.Refused!);
        }

        await using (run)
        {
            Response.ContentType = "application/zip";
            Response.Headers.ContentDisposition =
                new ContentDispositionHeaderValue("attachment") { FileName = run.FileName }.ToString();
            await run.WriteAsync(Response.Body, HttpContext.RequestAborted);
        }

        return new EmptyResult();
    }
}
