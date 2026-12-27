using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/auth/google/confirm")]
public class GoogleConfirmationController(GoogleSignIn google, Actor actor) : AuthControllerBase
{
    [HttpPost]
    [OpenBeforeTermsAccepted]
    [OpenWhilePendingDeletion]
    [Authorize]
    [CsrfChecked]
    public async Task<ActionResult<ApiResponse<GoogleUrlDto>>> Start([FromBody] GoogleConfirmDto confirmDto)
    {
        ArgumentNullException.ThrowIfNull(confirmDto);

        return Reply(await google.StartConfirmAsync(
            new GoogleFlowSession(actor.Id, actor.SessionId), Writes.Required(confirmDto.ReturnTo, "returnTo")));
    }
}
