using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/auth/google/sign-up")]
public class GoogleSignUpController(GoogleSignUp google) : ApiControllerBase
{
    [HttpGet]
    [OpenWhilePendingDeletion]
    [AllowAnonymous]
    public ActionResult<ApiResponse<GoogleSignUpPrefillDto>> Prefill() =>
        ToActionResult(google.Prefill(AuthCookies.ReadGoogleSignUp(Request)));

    [HttpPost]
    [OpenWhilePendingDeletion]
    [RateLimited(RateLimits.SignUp)]
    [AllowAnonymous]
    [CsrfChecked]
    public async Task<ActionResult<ApiResponse<SignedInDto>>> Finish([FromBody] GoogleSignUpDto signUpDto)
    {
        var signedUp = await google.FinishAsync(
            GoogleSignUpWrite.Of(signUpDto), AuthCookies.ReadGoogleSignUp(Request), Browser.Of(Request));
        if (signedUp.EndsTicket)
        {
            AuthCookies.ClearGoogleSignUp(Response);
        }

        AuthCookies.Write(Response, signedUp.Reply.Cookies);
        return ToActionResult(signedUp.Reply.Response);
    }
}
