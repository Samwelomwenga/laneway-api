namespace Laneway.Api;

public sealed record GoogleStart(Uri To, string? FlowCookie);

public sealed record GoogleReturn(string? Code, string? State, string? Error);

public sealed record GoogleFinish(Uri To, AuthCookiesChange Cookies, string? SignUpTicket = null);

public sealed record GoogleSignedIn(
    AuthCookiesChange Cookies, GoogleFailure? Failure = null, Guid? UserId = null, bool NeedsSignUp = false)
{
    public static GoogleSignedIn SignUpFirst { get; } = new(AuthCookiesChange.None, NeedsSignUp: true);

    public static GoogleSignedIn Refused(GoogleFailure failure, Guid? userId = null) =>
        new(AuthCookiesChange.None, failure, userId);
}

public sealed class GoogleSignIn(
    GoogleClient google,
    GoogleFlowCookies flows,
    GoogleSignUpTickets tickets,
    IAuthService auth,
    AppLinks links,
    AuthMeter meter,
    ILoggerFactory loggers)
{
    private const string AccessDenied = "access_denied";

    private readonly ILogger _log = loggers.CreateLogger(AuthLog.Category);

    public async Task<GoogleStart> StartAsync(string? returnTo)
    {
        var flow = flows.Start(returnTo);
        try
        {
            return new GoogleStart(await google.AuthorizeUrlAsync(flow), flows.Protect(flow));
        }
        catch (GoogleFlowException exception)
        {
            return new GoogleStart(Failed(exception.Failure), FlowCookie: null);
        }
    }

    public async Task<GoogleFinish> FinishAsync(GoogleReturn returned, string? flowCookie, Browser browser)
    {
        ArgumentNullException.ThrowIfNull(returned);

        try
        {
            var flow = flows.Open(flowCookie, returned.State);
            var identity = await google.RedeemAsync(CodeFrom(returned), flow);
            var signedIn = await auth.SignInWithGoogleAsync(identity, browser);
            if (signedIn.NeedsSignUp)
            {
                return new GoogleFinish(
                    links.To(AppRoutes.GoogleSignUp),
                    signedIn.Cookies,
                    tickets.Protect(tickets.Issue(identity, flow.ReturnTo)));
            }

            return signedIn.Failure is { } failure
                ? new GoogleFinish(Failed(failure, signedIn.UserId), AuthCookiesChange.None)
                : new GoogleFinish(links.To(flow.ReturnTo), signedIn.Cookies);
        }
        catch (GoogleFlowException exception)
        {
            return new GoogleFinish(Failed(exception.Failure), AuthCookiesChange.None);
        }
    }

    private static string CodeFrom(GoogleReturn returned) => returned switch
    {
        { Error: AccessDenied } => throw new GoogleFlowException(GoogleFailure.Cancelled),
        { Error: null or "", Code: { Length: > 0 } code } => code,
        _ => throw new GoogleFlowException(GoogleFailure.GoogleError)
    };

    private Uri Failed(GoogleFailure failure, Guid? userId = null)
    {
        _log.GoogleFlowFailed(failure, userId);
        meter.GoogleFlowFailed(failure);
        return links.ToSignInError(failure switch
        {
            GoogleFailure.Cancelled => "cancelled",
            GoogleFailure.EmailNotVerified => ErrorCodes.EmailNotVerified,
            GoogleFailure.EmailInUse => "emailInUse",
            _ => "failed"
        });
    }
}
