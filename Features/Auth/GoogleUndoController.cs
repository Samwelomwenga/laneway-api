using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/auth/google/undo-email-change")]
public class GoogleUndoController(GoogleSignIn google) : AuthControllerBase
{
    [HttpPost]
    [AllowAnonymous]
    [CsrfChecked]
    public async Task<ActionResult<ApiResponse<GoogleUrlDto>>> Start([FromBody] GoogleUndoDto undoDto)
    {
        ArgumentNullException.ThrowIfNull(undoDto);

        return Reply(await google.StartUndoAsync(Writes.Required(undoDto.Token, "token")));
    }
}
