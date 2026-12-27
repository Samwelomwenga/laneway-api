using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/auth/google")]
public class GoogleLinkController(GoogleSignIn google, Actor actor) : AuthControllerBase
{
    [HttpPost("link")]
    [RateLimited(RateLimits.PasswordCheck)]
    [Authorize]
    [CsrfChecked]
    public async Task<ActionResult<ApiResponse<GoogleUrlDto>>> StartLink([FromBody] CurrentPasswordDto passwordDto)
    {
        ArgumentNullException.ThrowIfNull(passwordDto);

        return Reply(await google.StartLinkAsync(
            new GoogleFlowSession(actor.Id, actor.SessionId), Writes.Required(passwordDto.Password, "password")));
    }
}
