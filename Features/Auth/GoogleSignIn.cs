namespace Laneway.Api;

public sealed record GoogleStart(Uri To, string? FlowCookie);

public sealed record GoogleUrlStart(AuthReply<GoogleUrlDto> Reply, string? FlowCookie);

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

    public async Task<GoogleUrlStart> StartConfirmAsync(GoogleFlowSession session, GoogleReturnPlace returnTo)
    {
        ArgumentNullException.ThrowIfNull(session);

        return await auth.HasPasswordAsync(session.UserId)
            ? NoStart(StatusCodes.Status409Conflict, ErrorCodes.HasPassword, UsePassword)
            : await StartForAsync(session, flows.StartConfirm(session, returnTo));
    }

    public async Task<GoogleUrlStart> StartLinkAsync(GoogleFlowSession session, string password)
    {
        ArgumentNullException.ThrowIfNull(session);

        var allowed = await auth.CheckGoogleLinkAsync(session.UserId, session.SessionId, password);
        return allowed.Response is { Success: false } refused
            ? new GoogleUrlStart(
                new AuthReply<GoogleUrlDto>(
                    ApiResponse<GoogleUrlDto>.ErrorResponse(refused.Message, refused.StatusCode, refused.Errors),
                    allowed.Cookies,
                    allowed.RetryAfter),
                FlowCookie: null)
            : await StartForAsync(session, flows.StartLink(session));
    }

    private async Task<GoogleUrlStart> StartForAsync(GoogleFlowSession session, GoogleFlow flow)
    {
        try
        {
            var url = new GoogleUrlDto(await google.AuthorizeUrlAsync(flow));
            return new GoogleUrlStart(
                AuthReply.Of(ApiResponse<GoogleUrlDto>.SuccessResponse(url)), flows.Protect(flow));
        }
        catch (GoogleFlowException exception)
        {
            Record(exception.Failure, session.UserId);
            return NoStart(StatusCodes.Status503ServiceUnavailable, ErrorCodes.GoogleUnavailable, GoogleDown);
        }
    }

    private static GoogleUrlStart NoStart(int status, string code, string message) => new(
        AuthReply.Of(ApiResponse<GoogleUrlDto>.ErrorResponse(message, status, [new ApiError(null, code, message)])),
        FlowCookie: null);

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
                    Return(flow, await auth.ConfirmWithGoogleAsync(asked, identity, browser), "googleConfirmed"),
                { Purpose: GoogleFlowPurpose.Link, Session: { } asked } =>
                    Return(flow, await auth.LinkWithGoogleAsync(asked, identity, browser), "googleLinked"),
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

    private GoogleFinish Return(GoogleFlow flow, GoogleSignedIn outcome, string done) =>
        outcome.Failure is { } failure
            ? new GoogleFinish(Failed(flow.ErrorPage(), failure, outcome.UserId), AuthCookiesChange.None)
            : new GoogleFinish(links.To($"{flow.ReturnTo}?{done}=1"), outcome.Cookies);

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
            GoogleFailure.LinkedElsewhere => "linkedElsewhere",
            _ => "failed"
        });
    }

    private void Record(GoogleFailure failure, Guid? userId)
    {
        _log.GoogleFlowFailed(failure, userId);
        meter.GoogleFlowFailed(failure);
    }
}
