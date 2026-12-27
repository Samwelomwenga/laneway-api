using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/auth/google/confirm")]
public class GoogleConfirmationController(GoogleSignIn google, Actor actor) : ApiControllerBase
{
    [HttpPost]
    [OpenBeforeTermsAccepted]
    [OpenWhilePendingDeletion]
    [Authorize]
    [CsrfChecked]
    public async Task<ActionResult<ApiResponse<GoogleUrlDto>>> Start([FromBody] GoogleConfirmDto confirmDto)
    {
        ArgumentNullException.ThrowIfNull(confirmDto);

        var start = await google.StartConfirmAsync(
            new GoogleFlowSession(actor.Id, actor.SessionId), Writes.Required(confirmDto.ReturnTo, "returnTo"));
        if (start.FlowCookie is { } flow)
        {
            AuthCookies.WriteGoogleFlow(Response, flow);
        }

        return ToActionResult(start.Response);
    }
}
