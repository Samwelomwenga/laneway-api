using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/terms")]
public class TermsController(ITermsService termsService) : ApiControllerBase
{
    [HttpPost("acceptances")]
    [OpenBeforeTermsAccepted]
    public async Task<ActionResult> Accept([FromBody] AcceptTermsDto acceptTermsDto)
    {
        return ToActionResult(await termsService.AcceptAsync(
            Writes.Required(acceptTermsDto.TermsVersion, "termsVersion")));
    }
}
