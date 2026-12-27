namespace Laneway.Api;

public sealed record GoogleStart(Uri To, string? FlowCookie);

public sealed record GoogleConfirmStart(ApiResponse<GoogleUrlDto> Response, string? FlowCookie);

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

    private const string UsePassword = "You have a password. Use it to confirm it's you.";

    private const string GoogleDown = "Google didn't answer. Try again.";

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
            return new GoogleStart(Failed(AppRoutes.SignIn, exception.Failure), FlowCookie: null);
        }
    }

    public async Task<GoogleConfirmStart> StartConfirmAsync(GoogleFlowSession session, GoogleReturnPlace returnTo)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (await auth.HasPasswordAsync(session.UserId))
        {
            return NoConfirm(StatusCodes.Status409Conflict, ErrorCodes.HasPassword, UsePassword);
        }

        var flow = flows.StartConfirm(session, returnTo);
        try
        {
            return new GoogleConfirmStart(
                ApiResponse<GoogleUrlDto>.SuccessResponse(new GoogleUrlDto(await google.AuthorizeUrlAsync(flow))),
                flows.Protect(flow));
        }
        catch (GoogleFlowException exception)
        {
            Record(exception.Failure, session.UserId);
            return NoConfirm(StatusCodes.Status503ServiceUnavailable, ErrorCodes.GoogleUnavailable, GoogleDown);
        }
    }

    private static GoogleConfirmStart NoConfirm(int status, string code, string message) => new(
        ApiResponse<GoogleUrlDto>.ErrorResponse(message, status, [new ApiError(null, code, message)]), FlowCookie: null);

    public async Task<GoogleFinish> FinishAsync(GoogleReturn returned, string? flowCookie, Browser browser)
    {
        ArgumentNullException.ThrowIfNull(returned);

        try
        {
            var flow = flows.Open(flowCookie, returned.State);
            var identity = await google.RedeemAsync(CodeFrom(returned), flow);
            return flow switch
            {
                { Purpose: GoogleFlowPurpose.SignIn } => await SignInAsync(flow, identity, browser),
                { Purpose: GoogleFlowPurpose.Confirm, Session: { } asked } =>
                    await ConfirmAsync(flow, asked, identity, browser),
                _ => throw new InvalidOperationException($"A {flow.Purpose} flow has no session to finish for.")
            };
        }
        catch (GoogleFlowException exception)
        {
            var failed = flows.Peek(flowCookie);
            return new GoogleFinish(
                Failed(failed?.ErrorPage() ?? AppRoutes.SignIn, exception.Failure, failed?.Session?.UserId),
                AuthCookiesChange.None);
        }
    }

    private async Task<GoogleFinish> SignInAsync(GoogleFlow flow, GoogleIdentity identity, Browser browser)
    {
        var signedIn = await auth.SignInWithGoogleAsync(identity, browser);
        if (signedIn.NeedsSignUp)
        {
            return new GoogleFinish(
                links.To(AppRoutes.GoogleSignUp),
                signedIn.Cookies,
                tickets.Protect(tickets.Issue(identity, flow.ReturnTo)));
        }

        return signedIn.Failure is { } failure
            ? new GoogleFinish(Failed(AppRoutes.SignIn, failure, signedIn.UserId), AuthCookiesChange.None)
            : new GoogleFinish(links.To(flow.ReturnTo), signedIn.Cookies);
    }

    private async Task<GoogleFinish> ConfirmAsync(
        GoogleFlow flow, GoogleFlowSession asked, GoogleIdentity identity, Browser browser)
    {
        var confirmed = await auth.ConfirmWithGoogleAsync(asked, identity, browser);
        return confirmed.Failure is { } failure
            ? new GoogleFinish(Failed(flow.ErrorPage(), failure, confirmed.UserId), AuthCookiesChange.None)
            : new GoogleFinish(links.To($"{flow.ReturnTo}?googleConfirmed=1"), confirmed.Cookies);
    }

    private static string CodeFrom(GoogleReturn returned) => returned switch
    {
        { Error: AccessDenied } => throw new GoogleFlowException(GoogleFailure.Cancelled),
        { Error: null or "", Code: { Length: > 0 } code } => code,
        _ => throw new GoogleFlowException(GoogleFailure.GoogleError)
    };

    private Uri Failed(string page, GoogleFailure failure, Guid? userId = null)
    {
        Record(failure, userId);
        return links.ToGoogleError(page, failure switch
        {
            GoogleFailure.Cancelled => "cancelled",
            GoogleFailure.EmailNotVerified => ErrorCodes.EmailNotVerified,
            GoogleFailure.EmailInUse => "emailInUse",
            GoogleFailure.WrongAccount => "wrongAccount",
            _ => "failed"
        });
    }

    private void Record(GoogleFailure failure, Guid? userId)
    {
        _log.GoogleFlowFailed(failure, userId);
        meter.GoogleFlowFailed(failure);
    }
}
