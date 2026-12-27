namespace Laneway.Api;

public sealed record GoogleSignedUp(AuthReply<SignedInDto> Reply, bool EndsTicket);

public sealed class GoogleSignUp(
    GoogleSignUpTickets tickets, IAuthService auth, AuthMeter meter, ILoggerFactory loggers)
{
    private const string StartAgain = "No Google sign-up is in progress. Start again with Google.";

    private readonly ILogger _log = loggers.CreateLogger(AuthLog.Category);

    public ApiResponse<GoogleSignUpPrefillDto> Prefill(string? cookie)
    {
        try
        {
            var ticket = tickets.Open(cookie);
            return ApiResponse<GoogleSignUpPrefillDto>.SuccessResponse(new GoogleSignUpPrefillDto(
                ticket.Email, ticket.EmailTrusted, ticket.FirstName, ticket.LastName, ticket.PhotoUrl, ticket.ReturnTo));
        }
        catch (GoogleFlowException exception)
        {
            return NoTicket<GoogleSignUpPrefillDto>(exception.Failure);
        }
    }

    public async Task<GoogleSignedUp> FinishAsync(GoogleSignUpWrite write, string? cookie, Browser browser)
    {
        GoogleSignUpTicket ticket;
        try
        {
            ticket = tickets.Open(cookie);
        }
        catch (GoogleFlowException exception)
        {
            return new GoogleSignedUp(AuthReply.Of(NoTicket<SignedInDto>(exception.Failure)), EndsTicket: false);
        }

        return await auth.SignUpWithGoogleAsync(write, ticket, browser);
    }

    private ApiResponse<T> NoTicket<T>(GoogleFailure failure)
    {
        _log.GoogleFlowFailed(failure, userId: null);
        meter.GoogleFlowFailed(failure);
        return ApiResponse<T>.ErrorResponse(
            StartAgain, StatusCodes.Status401Unauthorized, [new ApiError(null, ErrorCodes.NoGoogleSignUp, StartAgain)]);
    }
}
