using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

/// <summary>
/// The only GET routes with side effects. Both are full page loads, so every outcome of the flow is a
/// redirect into the web app. See ADR 0016.
/// </summary>
[ApiController]
[Route("api/v1/auth/google")]
public class GoogleAuthController(GoogleSignIn google) : ControllerBase
{
    public const string CallbackPath = "/api/v1/auth/google/callback";

    [HttpGet("start")]
    [OpenWhilePendingDeletion]
    [RateLimited(RateLimits.GoogleFlow)]
    [RedirectsWhenRateLimited]
    [AllowAnonymous]
    public async Task<ActionResult> Start([FromQuery] string? returnTo)
    {
        var start = await google.StartAsync(returnTo);
        if (start.FlowCookie is { } flow)
        {
            AuthCookies.WriteGoogleFlow(Response, flow);
        }

        return Redirect(start.To.AbsoluteUri);
    }

    [HttpGet("callback")]
    [OpenWhilePendingDeletion]
    [RateLimited(RateLimits.GoogleFlow)]
    [RedirectsWhenRateLimited(EndsGoogleFlow = true)]
    [AllowAnonymous]
    public async Task<ActionResult> Callback(
        [FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error)
    {
        var finish = await google.FinishAsync(
            new GoogleReturn(code, state, error), AuthCookies.ReadGoogleFlow(Request), Browser.Of(Request));
        AuthCookies.ClearGoogleFlow(Response);
        if (finish.SignUpTicket is { } ticket)
        {
            AuthCookies.WriteGoogleSignUp(Response, ticket);
        }
        else
        {
            AuthCookies.ClearOldGoogleSignUp(HttpContext);
        }

        AuthCookies.Write(Response, finish.Cookies);
        return Redirect(finish.To.AbsoluteUri);
    }
}
