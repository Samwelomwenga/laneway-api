using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

public abstract class AuthControllerBase : ApiControllerBase
{
    protected ActionResult Reply<T>(AuthReply<T> reply)
    {
        ArgumentNullException.ThrowIfNull(reply);

        AuthCookies.Write(Response, reply.Cookies);
        if (reply.RetryAfter is { } retryAfter)
        {
            Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        return ToActionResult(reply.Response);
    }

    protected ActionResult Reply(GoogleUrlStart start)
    {
        ArgumentNullException.ThrowIfNull(start);

        if (start.FlowCookie is { } flow)
        {
            AuthCookies.WriteGoogleFlow(Response, flow);
        }

        return Reply(start.Reply);
    }
}
