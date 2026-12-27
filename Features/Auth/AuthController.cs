using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/auth")]
public class AuthController : ApiControllerBase
{
    private readonly IAuthService _authService;
    private readonly Actor _actor;

    public AuthController(IAuthService authService, Actor actor)
    {
        _authService = authService;
        _actor = actor;
    }

    [HttpPost("sign-up")]
    [RateLimited(RateLimits.SignUp)]
    [AllowAnonymous]
    [CsrfChecked]
    public async Task<ActionResult<ApiResponse<object?>>> SignUp([FromBody] SignUpDto signUpDto)
    {
        return ToActionResult(await _authService.SignUpAsync(SignUpWrite.Of(signUpDto)));
    }

    [HttpPost("verify-email")]
    [AllowAnonymous]
    [CsrfChecked]
    public async Task<ActionResult<ApiResponse<SignedInDto>>> VerifyEmail([FromBody] VerifyEmailDto verifyEmailDto)
    {
        ArgumentNullException.ThrowIfNull(verifyEmailDto);

        return Reply(await _authService.VerifyEmailAsync(
            Writes.Required(verifyEmailDto.Token, "token"), Browser.Of(Request)));
    }

    [HttpPost("resend-verification")]
    [RateLimited(RateLimits.EmailRequest)]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<object?>>> ResendVerification(
        [FromBody] ResendVerificationDto resendDto)
    {
        ArgumentNullException.ThrowIfNull(resendDto);

        return ToActionResult(await _authService.ResendVerificationAsync(Writes.Required(resendDto.Email, "email")));
    }

    [HttpPost("forgot-password")]
    [RateLimited(RateLimits.EmailRequest)]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<object?>>> ForgotPassword([FromBody] ForgotPasswordDto forgotDto)
    {
        ArgumentNullException.ThrowIfNull(forgotDto);

        return ToActionResult(await _authService.ForgotPasswordAsync(Writes.Required(forgotDto.Email, "email")));
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<ActionResult> ResetPassword([FromBody] ResetPasswordDto resetDto)
    {
        ArgumentNullException.ThrowIfNull(resetDto);

        return Reply(await _authService.ResetPasswordAsync(
            Writes.Required(resetDto.Token, "token"), Writes.Required(resetDto.NewPassword, "newPassword")));
    }

    [HttpGet("username-available")]
    [RateLimited(RateLimits.UsernameCheck)]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<UsernameAvailabilityDto>>> UsernameAvailable(
        [FromQuery] UsernameCheckDto check)
    {
        ArgumentNullException.ThrowIfNull(check);

        return ToActionResult(await _authService.UsernameAvailableAsync(check.Username));
    }

    [HttpPost("sign-in")]
    [RateLimited(RateLimits.SignIn)]
    [AllowAnonymous]
    [CsrfChecked]
    public async Task<ActionResult<ApiResponse<SignedInDto>>> SignIn([FromBody] SignInDto signInDto)
    {
        return Reply(await _authService.SignInAsync(SignInWrite.Of(signInDto), Browser.Of(Request)));
    }

    [HttpPost("refresh")]
    [RateLimited(RateLimits.Refresh)]
    [AllowAnonymous]
    [CsrfChecked]
    public async Task<ActionResult<ApiResponse<SignedInDto>>> Refresh()
    {
        return Reply(await _authService.RefreshAsync(AuthCookies.ReadRefresh(Request)));
    }

    [HttpPost("sign-out")]
    [OpenBeforeTermsAccepted]
    [OpenWhilePendingDeletion]
    [Authorize]
    public async Task<ActionResult> SignOutOfThisSession()
    {
        return Reply(await _authService.SignOutAsync(_actor.Id, _actor.SessionId));
    }

    [HttpPost("sign-out-everywhere")]
    [OpenBeforeTermsAccepted]
    [OpenWhilePendingDeletion]
    [Authorize]
    public async Task<ActionResult> SignOutEverywhere()
    {
        return Reply(await _authService.SignOutEverywhereAsync(_actor.Id));
    }

    [HttpGet("sessions")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<List<SessionDto>>>> ListSessions()
    {
        return ToActionResult(await _authService.ListSessionsAsync(_actor.Id, _actor.SessionId));
    }

    [HttpPost("sessions/{sessionId:guid}/sign-out")]
    [Authorize]
    public async Task<ActionResult> EndSession(Guid sessionId)
    {
        return Reply(await _authService.EndSessionAsync(_actor.Id, _actor.SessionId, sessionId));
    }

    [HttpPost("change-password")]
    [RateLimited(RateLimits.PasswordCheck)]
    [Authorize]
    public async Task<ActionResult> ChangePassword([FromBody] ChangePasswordDto changePasswordDto)
    {
        return Reply(await _authService.ChangePasswordAsync(
            _actor.Id, _actor.SessionId, ChangePasswordWrite.Of(changePasswordDto)));
    }

    [HttpPost("add-password")]
    [RateLimited(RateLimits.PasswordCheck)]
    [Authorize]
    [CsrfChecked]
    public async Task<ActionResult> AddPassword([FromBody] AddPasswordDto addPasswordDto)
    {
        ArgumentNullException.ThrowIfNull(addPasswordDto);

        return Reply(await _authService.AddPasswordAsync(
            _actor.Id, _actor.SessionId, Writes.Required(addPasswordDto.NewPassword, "newPassword")));
    }

    [HttpPost("change-email")]
    [RateLimited(RateLimits.PasswordCheck)]
    [Authorize]
    public async Task<ActionResult> ChangeEmail([FromBody] ChangeEmailDto changeEmailDto)
    {
        return Reply(await _authService.ChangeEmailAsync(_actor.Id, _actor.SessionId, ChangeEmailWrite.Of(changeEmailDto)));
    }

    [HttpPost("confirm-email-change")]
    [AllowAnonymous]
    public async Task<ActionResult> ConfirmEmailChange([FromBody] ConfirmEmailChangeDto confirmDto)
    {
        ArgumentNullException.ThrowIfNull(confirmDto);

        return Reply(await _authService.ConfirmEmailChangeAsync(
            Writes.Required(confirmDto.Token, "token"), Request.Headers.UserAgent.ToString()));
    }

    [HttpPost("undo-email-change")]
    [AllowAnonymous]
    public async Task<ActionResult> UndoEmailChange([FromBody] UndoEmailChangeDto undoDto)
    {
        ArgumentNullException.ThrowIfNull(undoDto);

        return Reply(await _authService.UndoEmailChangeAsync(
            Writes.Required(undoDto.Token, "token"),
            Writes.Required(undoDto.RecentPassword, "recentPassword"),
            Writes.Required(undoDto.NewPassword, "newPassword")));
    }

    [HttpGet("deletion-preview")]
    [OpenBeforeTermsAccepted]
    [Authorize]
    public async Task<ActionResult<ApiResponse<DeleteRequestDto>>> PreviewDeletion()
    {
        return ToActionResult(await _authService.PreviewDeletionAsync(_actor.Id));
    }

    [HttpPost("delete-user")]
    [OpenBeforeTermsAccepted]
    [RateLimited(RateLimits.PasswordCheck)]
    [Authorize]
    public async Task<ActionResult> DeleteUser([FromBody] DeleteUserDto deleteUserDto)
    {
        return Reply(await _authService.DeleteUserAsync(_actor.Id, _actor.SessionId, DeleteUserWrite.Of(deleteUserDto)));
    }

    [HttpPost("cancel-deletion")]
    [OpenBeforeTermsAccepted]
    [OpenWhilePendingDeletion]
    [Authorize]
    public async Task<ActionResult> CancelDeletion()
    {
        return Reply(await _authService.CancelDeletionAsync(_actor.Id, _actor.SessionId));
    }

    [HttpPost("delete-request")]
    [RateLimited(RateLimits.EmailRequest)]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<object?>>> AskToDelete([FromBody] DeleteRequestAskDto askDto)
    {
        ArgumentNullException.ThrowIfNull(askDto);

        return ToActionResult(await _authService.AskToDeleteAsync(Writes.Required(askDto.Email, "email")));
    }

    [HttpPost("delete-request/preview")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<DeleteRequestDto>>> PreviewDeleteRequest(
        [FromBody] DeleteRequestTokenDto tokenDto)
    {
        ArgumentNullException.ThrowIfNull(tokenDto);

        return ToActionResult(await _authService.PreviewDeleteRequestAsync(Writes.Required(tokenDto.Token, "token")));
    }

    [HttpPost("delete-request/confirm")]
    [AllowAnonymous]
    public async Task<ActionResult> ConfirmDeleteRequest([FromBody] DeleteRequestTokenDto tokenDto)
    {
        ArgumentNullException.ThrowIfNull(tokenDto);

        return Reply(await _authService.ConfirmDeleteRequestAsync(Writes.Required(tokenDto.Token, "token")));
    }

    private ActionResult Reply<T>(AuthReply<T> reply)
    {
        AuthCookies.Write(Response, reply.Cookies);
        if (reply.RetryAfter is { } retryAfter)
        {
            Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        return ToActionResult(reply.Response);
    }
}
