using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Laneway.Api;

public interface IAuthService
{
    Task<ApiResponse<object?>> SignUpAsync(SignUpWrite write);
    Task<AuthReply<SignedInDto>> VerifyEmailAsync(string token, Browser browser);
    Task<ApiResponse<object?>> ResendVerificationAsync(string email);
    Task<ApiResponse<object?>> ForgotPasswordAsync(string email);
    Task<AuthReply<bool>> ResetPasswordAsync(string token, string newPassword);
    Task<ApiResponse<UsernameAvailabilityDto>> UsernameAvailableAsync(string? username);
    Task<AuthReply<SignedInDto>> SignInAsync(SignInWrite write, Browser browser);
    Task<GoogleSignedUp> SignUpWithGoogleAsync(GoogleSignUpWrite write, GoogleSignUpTicket ticket, Browser browser);
    Task<GoogleSignedIn> SignInWithGoogleAsync(GoogleIdentity identity, Browser browser);
    Task<GoogleSignedIn> ConfirmWithGoogleAsync(GoogleFlowSession asked, GoogleIdentity identity, Browser browser);
    Task<bool> HasPasswordAsync(Guid userId);

    /// <summary>Succeeds when the password is right and the user has no Google link yet. It adds no link.</summary>
    Task<AuthReply<bool>> CheckGoogleLinkAsync(Guid userId, Guid sessionId, string password);

    Task<GoogleSignedIn> LinkWithGoogleAsync(GoogleFlowSession asked, GoogleIdentity identity, Browser browser);
    Task<AuthReply<UndoNeedsGoogleDto>> UnlinkGoogleAsync(Guid userId, Guid sessionId, string password);
    Task<AuthReply<SignedInDto>> RefreshAsync(string? presented);
    Task<AuthReply<bool>> SignOutAsync(Guid userId, Guid sessionId);
    Task<AuthReply<bool>> SignOutEverywhereAsync(Guid userId);
    Task<ApiResponse<List<SessionDto>>> ListSessionsAsync(Guid userId, Guid currentSessionId);
    Task<AuthReply<bool>> EndSessionAsync(Guid userId, Guid currentSessionId, Guid sessionId);
    Task<AuthReply<bool>> ChangePasswordAsync(Guid userId, Guid sessionId, ChangePasswordWrite write);
    Task<AuthReply<bool>> AddPasswordAsync(Guid userId, Guid sessionId, string newPassword);
    Task<AuthReply<bool>> ChangeEmailAsync(Guid userId, Guid sessionId, ChangeEmailWrite write);
    Task<AuthReply<bool>> ConfirmEmailChangeAsync(string token, string? userAgent);
    Task<AuthReply<bool>> UndoEmailChangeAsync(string token, string recentPassword, string newPassword);

    /// <summary>Succeeds with the user's id when the link is live, takes Google, and its address is free. It undoes nothing.</summary>
    Task<AuthReply<Guid>> CheckGoogleUndoAsync(string token);

    Task<GoogleSignedIn> UndoEmailChangeWithGoogleAsync(GoogleFlowUndo asked, GoogleIdentity identity);
    Task<AuthReply<bool>> DeleteUserAsync(Guid userId, Guid sessionId, DeleteUserWrite write);
    Task<AuthReply<bool>> CancelDeletionAsync(Guid userId, Guid sessionId);
    Task<ApiResponse<object?>> AskToDeleteAsync(string email);
    Task<ApiResponse<DeleteRequestDto>> PreviewDeleteRequestAsync(string token);
    Task<ApiResponse<DeleteRequestDto>> PreviewDeletionAsync(Guid userId);
    Task<AuthReply<bool>> ConfirmDeleteRequestAsync(string token);

    /// <summary>
    /// Runs <paramref name="action"/> in a transaction once the user gives their password, or has a live Google
    /// confirmation if they have no password. A refused action must write nothing: the password path still commits, and
    /// the Google path rolls back to keep the confirmation for the next try.
    /// </summary>
    Task<AuthReply<bool>> WithProofAsync(
        Guid userId,
        Guid sessionId,
        string? password,
        PasswordCheckedEndpoint endpoint,
        Func<User, DateTime, Task<AuthReply<bool>>> action);
}

public sealed class AuthService(
    ApplicationDbContext database,
    Passwords passwords,
    PasswordPolicy passwordPolicy,
    AccessTokens tokens,
    AuthMeter meter,
    Messages messages,
    Invites invites,
    ErasureSignal erasures,
    TimeProvider time,
    ILoggerFactory loggers) : IAuthService
{
    private const string IncorrectCredentials = "Email or password is incorrect.";

    private const string CheckYourEmail = "Check your email to finish signing up.";

    private const string CheckYourEmailForReset = "If this email belongs to a user, we sent a reset link to it.";

    private const string ConfirmEmailFirst = "Confirm your email before signing in. Check your inbox for the link.";

    private const string GoogleSignUpTaken = "This Google account or email signed up meanwhile. Start again with Google.";

    private const int GoogleSignUpAttempts = 3;

    private const string RefreshedElsewhere = "Another request refreshed this session. Retry with its cookie.";

    private const string CheckYourEmailForDeletion = "If this email belongs to a user, we sent a delete link to it.";

    private static readonly string ConfirmFirst =
        $"Confirm with Google, then try again within {GoogleConfirmation.Lifetime.TotalMinutes:0} minutes.";

    private const string AlreadyHasPassword = "You already have a password. Change it with your current one instead.";

    private const string AlreadyLinkedGoogle = "You already have Google linked. Unlink it to link another Google account.";

    private const string NotLinkedGoogle = "You have no Google account linked.";

    private const string GoogleIsOnlyWayIn = "Google is your only way to sign in. Add a password first.";

    private const string UndoNeedsGoogle =
        "You changed your email recently, and Google is how you'd undo it. You can't unlink it yet.";

    private const string TooManyWrongPasswords = "Too many wrong passwords. Try again after the Retry-After delay.";

    private readonly ILogger _log = loggers.CreateLogger(AuthLog.Category);

    public async Task<ApiResponse<object?>> SignUpAsync(SignUpWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);

        var fields = write.User;
        if (await UsernameTakenAsync(fields.Username, fields.Email))
        {
            return UsernameTaken<object?>();
        }

        if (await passwordPolicy.CheckAsync(write.Password, fields.Username, fields.Email) is { } refused)
        {
            return ApiResponse<object?>.ErrorResponse("Invalid data", StatusCodes.Status400BadRequest, [refused]);
        }

        var passwordHash = passwords.Hash(write.Password);
        var now = time.GetUtcNow().UtcDateTime;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var transaction = await database.Database.BeginTransactionAsync();
                var outcome = await SignUpUserAsync(fields, passwordHash, write.TermsVersion, now);
                await database.SaveChangesAsync();
                await transaction.CommitAsync();

                LogVerification(outcome);
                return CheckEmail<object?>();
            }
            catch (DbUpdateException exception)
                when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                database.ChangeTracker.Clear();
                if (await UsernameTakenAsync(fields.Username, fields.Email))
                {
                    return UsernameTaken<object?>();
                }

                if (attempt > 1 || !await database.Users.AnyAsync(u => u.Email == fields.Email))
                {
                    throw;
                }
            }
        }
    }

    private async Task<Verification> SignUpUserAsync(
        NewUser fields, string passwordHash, DateOnly termsVersion, DateTime now)
    {
        var heldBy = await database.Users
            .Where(u => u.Email == fields.Email)
            .Select(u => (Guid?)u.Id)
            .SingleOrDefaultAsync();
        if (heldBy is null)
        {
            var user = UserRules.Create(fields, passwordHash, now);
            database.Users.Add(user);
            AcceptTerms(user, termsVersion, now);
            return await IssueVerificationAsync(user.Id, fields.Email, now);
        }

        await database.TryLockUserAsync(heldBy.Value);
        var held = await database.Users.SingleOrDefaultAsync(u => u.Id == heldBy);
        if (held is null)
        {
            return Verification.Nothing;
        }

        if (held.Verified)
        {
            return Verification.Skip(held.Id, MessageSkip.Verified);
        }

        if (await AddressCap.ReachedAsync(database, held.Id, now))
        {
            return Verification.Skip(held.Id, MessageSkip.AddressCapped);
        }

        await TakeOverAsync(held, fields, passwordHash, now);
        AcceptTerms(held, termsVersion, now);
        return await IssueVerificationAsync(held.Id, held.Email, now);
    }

    private async Task TakeOverAsync(User held, NewUser fields, string? passwordHash, DateTime now)
    {
        held.Replace(fields, passwordHash, now);
        await database.PasswordHistory.Where(h => h.UserId == held.Id).ExecuteDeleteAsync();
        await database.ExternalLogins.Where(l => l.UserId == held.Id).ExecuteDeleteAsync();
        await database.TermsAcceptances.Where(a => a.UserId == held.Id).ExecuteDeleteAsync();
        await DeleteVerificationAsync(held.Id);
    }

    public async Task<GoogleSignedUp> SignUpWithGoogleAsync(
        GoogleSignUpWrite write, GoogleSignUpTicket ticket, Browser browser)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentNullException.ThrowIfNull(browser);

        for (var attempt = 1; ; attempt++)
        {
            database.ChangeTracker.Clear();
            if (await IdentityOrEmailTakenAsync(ticket) is var (failure, userId))
            {
                _log.GoogleFlowFailed(failure, userId);
                meter.GoogleFlowFailed(failure);
                return new GoogleSignedUp(
                    AuthReply.Of(UserRules.AlreadyExists<SignedInDto>(
                        [new ApiError(null, ErrorCodes.Duplicate, GoogleSignUpTaken)])),
                    EndsTicket: true);
            }

            if (await UsernameTakenAsync(write.Username, ticket.Email))
            {
                return new GoogleSignedUp(AuthReply.Of(UsernameTaken<SignedInDto>()), EndsTicket: false);
            }

            try
            {
                if (await TrySignUpWithGoogleAsync(write, ticket, browser) is { } reply)
                {
                    return new GoogleSignedUp(reply, EndsTicket: true);
                }
            }
            catch (DbUpdateException exception)
                when (attempt < GoogleSignUpAttempts
                    && exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                continue;
            }
        }
    }

    private async Task<(GoogleFailure Failure, Guid UserId)?> IdentityOrEmailTakenAsync(GoogleSignUpTicket ticket)
    {
        if (await GoogleLinksOf(ticket.Subject).Select(l => (Guid?)l.UserId).SingleOrDefaultAsync() is { } linked)
        {
            return (GoogleFailure.IdentityLinked, linked);
        }

        var holder = await database.Users
            .Where(u => u.Email == ticket.Email && u.Verified)
            .Select(u => (Guid?)u.Id)
            .SingleOrDefaultAsync();
        return holder is { } userId ? (GoogleFailure.EmailInUse, userId) : null;
    }

    private async Task<AuthReply<SignedInDto>?> TrySignUpWithGoogleAsync(
        GoogleSignUpWrite write, GoogleSignUpTicket ticket, Browser browser)
    {
        var fields = write.UserWith(ticket.Email, ticket.PhotoUrl);
        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await database.Database.BeginTransactionAsync();
        var heldBy = await database.Users
            .Where(u => u.Email == ticket.Email)
            .Select(u => (Guid?)u.Id)
            .SingleOrDefaultAsync();
        User user;
        if (heldBy is { } heldId)
        {
            await database.TryLockUserAsync(heldId);
            var held = await database.Users.SingleOrDefaultAsync(u => u.Id == heldId && !u.Verified);
            if (held is null || await GoogleLinksOf(ticket.Subject).AnyAsync())
            {
                return null;
            }

            if (!ticket.EmailTrusted && await AddressCap.ReachedAsync(database, heldId, now))
            {
                LogVerification(Verification.Skip(heldId, MessageSkip.AddressCapped));
                return AuthReply.Of(CheckEmail<SignedInDto>());
            }

            await TakeOverAsync(held, fields, passwordHash: null, now);
            (held.FailedSignInCount, held.LastFailedSignInAt, held.SignInBlockedUntil) = (0, null, null);
            user = held;
        }
        else
        {
            user = UserRules.Create(fields, passwordHash: null, now);
            database.Users.Add(user);
        }

        user.Verified = ticket.EmailTrusted;
        AcceptTerms(user, write.TermsVersion, now);
        database.ExternalLogins.Add(ExternalLogin.Google(user.Id, ticket.Subject, now));
        if (!ticket.EmailTrusted)
        {
            var outcome = await IssueVerificationAsync(user.Id, user.Email, now);
            await database.SaveChangesAsync();
            await transaction.CommitAsync();

            LogVerification(outcome);
            return AuthReply.Of(CheckEmail<SignedInDto>());
        }

        await database.SaveChangesAsync();
        var converted = await invites.ConvertAsync(user.Id);
        var started = await StartSessionAsync(user.Id, browser, now);
        await transaction.CommitAsync();

        _log.SignUp(user.Id);
        invites.LogConverted(converted);
        return SessionStarted(started, now, "Signed up");
    }

    private IQueryable<ExternalLogin> GoogleLinksOf(string subject) =>
        database.ExternalLogins.Where(l => l.Provider == ExternalLoginProvider.Google && l.Subject == subject);

    private IQueryable<ExternalLogin> GoogleLinkOf(Guid userId) =>
        database.ExternalLogins.Where(l => l.UserId == userId && l.Provider == ExternalLoginProvider.Google);

    private void AcceptTerms(User user, DateOnly termsVersion, DateTime now)
    {
        user.AgeConfirmedAt = now;
        database.TermsAcceptances.Add(TermsAcceptance.Of(user.Id, termsVersion, now));
    }

    public async Task<ApiResponse<object?>> ResendVerificationAsync(string email)
    {
        ArgumentNullException.ThrowIfNull(email);

        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await database.Database.BeginTransactionAsync();
        var outcome = await ResendToAsync(email, now);
        await database.SaveChangesAsync();
        await transaction.CommitAsync();

        LogVerification(outcome);
        return CheckEmail<object?>();
    }

    private async Task<Verification> ResendToAsync(string email, DateTime now)
    {
        var userId = await database.Users.Where(u => u.Email == email).Select(u => (Guid?)u.Id).SingleOrDefaultAsync();
        if (userId is not { } id || !await database.TryLockUserAsync(id))
        {
            return Verification.Skip(null, MessageSkip.UnknownUser);
        }

        if (await database.Users.Where(u => u.Id == id).Select(u => u.Verified).SingleAsync())
        {
            return Verification.Skip(id, MessageSkip.Verified);
        }

        if (await AddressCap.ReachedAsync(database, id, now))
        {
            return Verification.Skip(id, MessageSkip.AddressCapped);
        }

        if (await SuppressedAsync(email, MessageType.VerifyEmail))
        {
            return Verification.Skip(id, MessageSkip.Suppressed);
        }

        await DeleteVerificationAsync(id);
        AddVerification(id, now);
        return new Verification(id, SignedUp: false, Skipped: null);
    }

    public async Task<ApiResponse<object?>> ForgotPasswordAsync(string email)
    {
        ArgumentNullException.ThrowIfNull(email);

        await EmailVerifiedUserAsync(email, _ => MessageType.ResetPassword, async (user, now) =>
            messages.Add(new ResetPassword(user.Id, user.Username, await ResetNoteAsync(user))
            {
                Token = await ReissueTokenAsync(user.Id, AuthTokenKind.Reset, AuthToken.ResetLifetime, now)
            }));
        return ApiResponse<object?>.SuccessResponse(null, CheckYourEmailForReset, StatusCodes.Status202Accepted);
    }

    private async Task<ResetPasswordNote> ResetNoteAsync(User user)
    {
        if (!await GoogleLinkOf(user.Id).AnyAsync())
        {
            return ResetPasswordNote.None;
        }

        return user.PasswordHash is null ? ResetPasswordNote.AddsPassword : ResetPasswordNote.GoogleStaysLinked;
    }

    private async Task EmailVerifiedUserAsync(
        string email, Func<User?, MessageType> typeFor, Func<User, DateTime, Task> send)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await database.Database.BeginTransactionAsync();
        var outcome = await SendOrSkipAsync(email, typeFor, send, now);
        await database.SaveChangesAsync();
        await transaction.CommitAsync();

        if (outcome.Skipped is { } skipped)
        {
            _log.MessageSkipped(outcome.Type, skipped, outcome.UserId);
        }
    }

    private async Task<Emailed> SendOrSkipAsync(
        string email, Func<User?, MessageType> typeFor, Func<User, DateTime, Task> send, DateTime now)
    {
        var userId = await database.Users.Where(u => u.Email == email).Select(u => (Guid?)u.Id).SingleOrDefaultAsync();
        if (userId is not { } id || !await database.TryLockUserAsync(id))
        {
            return new Emailed(null, typeFor(null), MessageSkip.UnknownUser);
        }

        var user = await database.Users.AsNoTracking().SingleAsync(u => u.Id == id);
        var type = typeFor(user);
        if (!user.Verified)
        {
            return new Emailed(id, type, MessageSkip.Unverified);
        }

        if (await AddressCap.ReachedAsync(database, id, now))
        {
            return new Emailed(id, type, MessageSkip.AddressCapped);
        }

        if (await SuppressedAsync(email, type))
        {
            return new Emailed(id, type, MessageSkip.Suppressed);
        }

        await send(user, now);
        return new Emailed(id, type, Skipped: null);
    }

    private sealed record Emailed(Guid? UserId, MessageType Type, string? Skipped);

    private async Task<string> ReissueTokenAsync(Guid userId, AuthTokenKind kind, TimeSpan lifetime, DateTime now)
    {
        await DeleteTokensAsync(userId, kind);
        var (row, value) = AuthToken.Issue(userId, kind, lifetime, now);
        database.AuthTokens.Add(row);
        return value;
    }

    public async Task<AuthReply<bool>> ResetPasswordAsync(string token, string newPassword)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(newPassword);

        var hash = AuthToken.Hash(token);
        var now = time.GetUtcNow().UtcDateTime;
        var user = await database.AuthTokens
            .Where(t => t.TokenHash == hash && t.Kind == AuthTokenKind.Reset && t.ExpiresAt > now)
            .Join(database.Users, t => t.UserId, u => u.Id, (_, u) => u)
            .AsNoTracking()
            .SingleOrDefaultAsync();
        if (user is null)
        {
            return InvalidLink();
        }

        if (await NewPasswordRefusedAsync(newPassword, user.Username, user.Email) is { } refused)
        {
            return refused;
        }

        var newHash = passwords.Hash(newPassword);
        await using var transaction = await database.Database.BeginTransactionAsync();
        var used = await database.TryLockUserAsync(user.Id)
            && await database.AuthTokens.Where(t => t.TokenHash == hash && t.ExpiresAt > now).ExecuteDeleteAsync() == 1;
        if (!used)
        {
            return InvalidLink();
        }

        var replacedHash = await ReplacePasswordAsync(user.Id, newHash, now);
        await database.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(u => u
            .SetProperty(e => e.FailedSignInCount, 0)
            .SetProperty(e => e.LastFailedSignInAt, (DateTime?)null)
            .SetProperty(e => e.SignInBlockedUntil, (DateTime?)null));
        await DeleteTokensAsync(user.Id, AuthTokenKind.ChangeEmail);
        var ended = await EndAllAsync(user.Id, keep: null, SessionEndReason.PasswordReset, now);
        var how = replacedHash is null ? PasswordChangeHow.AddedByReset : PasswordChangeHow.Reset;
        messages.Add(new PasswordChanged(user.Id, how, now, UserAgent: null, user.TimeZone));
        await database.SaveChangesAsync();
        await transaction.CommitAsync();

        _log.PasswordReset(user.Id);
        LogEnded(user.Id, ended, SessionEndReason.PasswordReset);
        return NoContent("Password reset", AuthCookiesChange.None);
    }

    private async Task<string?> ReplacePasswordAsync(Guid userId, string newHash, DateTime now)
    {
        var replaced = await database.Users.Where(u => u.Id == userId).Select(u => u.PasswordHash).SingleAsync();
        if (replaced is not null)
        {
            database.PasswordHistory.Add(PasswordHistoryEntry.Of(userId, replaced, now));
        }

        await database.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u
            .SetProperty(e => e.PasswordHash, newHash)
            .SetProperty(e => e.UpdatedAt, now)
            .SetProperty(e => e.UpdatedBy, userId));
        return replaced;
    }

    private async Task<AuthReply<bool>?> NewPasswordRefusedAsync(string newPassword, string username, string email)
    {
        if (Passwords.Length(newPassword) < Passwords.MinimumLength)
        {
            return Invalid(new ApiError(
                "newPassword",
                ErrorCodes.TooShort,
                $"'newPassword' must be at least {Passwords.MinimumLength} characters."));
        }

        return await passwordPolicy.CheckAsync(newPassword, username, email, "newPassword") is { } refused
            ? Invalid(refused)
            : null;
    }

    private static AuthReply<bool> InvalidLink() => Invalid(InvalidTokenError());

    private static ApiError InvalidTokenError() =>
        new("token", ErrorCodes.InvalidToken, "This link is invalid or has expired.");

    private async Task<Verification> IssueVerificationAsync(Guid userId, string email, DateTime now)
    {
        if (await SuppressedAsync(email, MessageType.VerifyEmail))
        {
            return new Verification(userId, SignedUp: true, MessageSkip.Suppressed);
        }

        AddVerification(userId, now);
        return new Verification(userId, SignedUp: true, Skipped: null);
    }

    private async Task<bool> SuppressedAsync(string email, MessageType type) =>
        await Suppressions.StoppingAsync(database, email, MessageRoutes.For(type), CancellationToken.None) is not null;

    private void LogVerification(Verification outcome)
    {
        if (outcome is { SignedUp: true, UserId: { } signedUp })
        {
            _log.SignUp(signedUp);
        }

        if (outcome.Skipped is { } reason)
        {
            _log.MessageSkipped(MessageType.VerifyEmail, reason, outcome.UserId);
        }
    }

    private sealed record Verification(Guid? UserId, bool SignedUp, string? Skipped)
    {
        public static Verification Nothing { get; } = new(null, SignedUp: false, Skipped: null);

        public static Verification Skip(Guid? userId, string reason) => new(userId, SignedUp: false, reason);
    }

    private static ApiResponse<T> CheckEmail<T>() =>
        ApiResponse<T>.SuccessResponse(default!, CheckYourEmail, StatusCodes.Status202Accepted);

    private Task DeleteVerificationAsync(Guid userId) => DeleteTokensAsync(userId, AuthTokenKind.Verification);

    private Task DeleteTokensAsync(Guid userId, params AuthTokenKind[] kinds) =>
        database.AuthTokens.Where(t => t.UserId == userId && kinds.Contains(t.Kind)).ExecuteDeleteAsync();

    private void AddVerification(Guid userId, DateTime now)
    {
        var (row, value) = AuthToken.Issue(userId, AuthTokenKind.Verification, AuthToken.VerificationLifetime, now);
        database.AuthTokens.Add(row);
        messages.Add(new VerifyEmail(userId) { Token = value });
    }

    private Task<bool> UsernameTakenAsync(string username, string email) =>
        database.Users.AnyAsync(u => u.Username == username && (u.Verified || u.Email != email));

    private static ApiResponse<T> UsernameTaken<T>() =>
        UserRules.AlreadyExists<T>(
            [new ApiError("username", ErrorCodes.Duplicate, "A user with this username already exists.")]);

    public async Task<AuthReply<SignedInDto>> VerifyEmailAsync(string token, Browser browser)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(browser);

        var hash = AuthToken.Hash(token);
        var now = time.GetUtcNow().UtcDateTime;
        var userId = await database.AuthTokens
            .Where(t => t.TokenHash == hash && t.Kind == AuthTokenKind.Verification && t.ExpiresAt > now)
            .Select(t => (Guid?)t.UserId)
            .SingleOrDefaultAsync();
        if (userId is not { } id)
        {
            return InvalidToken();
        }

        await using var transaction = await database.Database.BeginTransactionAsync();
        var used = await database.TryLockUserAsync(id)
            && await database.AuthTokens.Where(t => t.TokenHash == hash && t.ExpiresAt > now).ExecuteDeleteAsync() == 1;
        if (!used)
        {
            return InvalidToken();
        }

        await database.Users.Where(u => u.Id == id).ExecuteUpdateAsync(u => u
            .SetProperty(e => e.Verified, true)
            .SetProperty(e => e.FailedSignInCount, 0)
            .SetProperty(e => e.LastFailedSignInAt, (DateTime?)null)
            .SetProperty(e => e.SignInBlockedUntil, (DateTime?)null)
            .SetProperty(e => e.UpdatedAt, now)
            .SetProperty(e => e.UpdatedBy, id));
        var converted = await invites.ConvertAsync(id);
        var started = await StartSessionAsync(id, browser, now);
        await transaction.CommitAsync();
        invites.LogConverted(converted);

        return SessionStarted(started, now, "Email verified");
    }

    private static AuthReply<SignedInDto> InvalidToken() =>
        AuthReply.Of(ApiResponse<SignedInDto>.ErrorResponse(
            "Invalid data",
            StatusCodes.Status400BadRequest,
            [new ApiError("token", ErrorCodes.InvalidToken, "This link is invalid or has expired.")]));

    public async Task<ApiResponse<UsernameAvailabilityDto>> UsernameAvailableAsync(string? username)
    {
        var name = Usernames.Normalize(username);
        var available = name is not null
            && Usernames.IsValid(name)
            && !await database.Users.AnyAsync(user => user.Username == name);
        return ApiResponse<UsernameAvailabilityDto>.SuccessResponse(
            new UsernameAvailabilityDto(available), "Username checked", StatusCodes.Status200OK);
    }

    public async Task<AuthReply<SignedInDto>> SignInAsync(SignInWrite write, Browser browser)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(browser);

        var user = await database.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == write.Email);
        if (user is null)
        {
            passwords.VerifyDummy(write.Password);
            return Rejected(userId: null, SignInResult.UnknownUser);
        }

        var now = time.GetUtcNow().UtcDateTime;
        var check = passwords.Verify(user, write.Password);
        if (SignInBlock.IsBlocked(user, now))
        {
            return Rejected(user.Id, SignInResult.Blocked);
        }

        if (user.PasswordHash is null)
        {
            return Rejected(user.Id, SignInResult.WrongPassword);
        }

        if (!check.Matched)
        {
            return await CountFailureAsync(user, now) is null
                ? Rejected(user.Id, SignInResult.WrongPassword)
                : Rejected(user.Id, SignInResult.Blocked);
        }

        if (!user.Verified)
        {
            _log.SignInFailed(user.Id, blocked: false);
            meter.SignInAttempted(SignInResult.Unverified);
            return AuthReply.Of(ApiResponse<SignedInDto>.ErrorResponse(
                ConfirmEmailFirst,
                StatusCodes.Status403Forbidden,
                [new ApiError(null, ErrorCodes.EmailNotVerified, ConfirmEmailFirst)]));
        }

        await using var transaction = await database.Database.BeginTransactionAsync();
        if (!await ClearFailuresAsync(user, check, now))
        {
            return Rejected(user.Id, SignInResult.Blocked);
        }

        var started = await StartSessionAsync(user.Id, browser, now);
        await transaction.CommitAsync();

        return SessionStarted(started, now, "Signed in");
    }

    public async Task<GoogleSignedIn> SignInWithGoogleAsync(GoogleIdentity identity, Browser browser)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(browser);

        var links = GoogleLinksOf(identity.Subject);
        if (await links.Select(l => (Guid?)l.UserId).SingleOrDefaultAsync() is not { } userId)
        {
            return await SignInUnlinkedAsync(identity, browser);
        }

        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(userId);
        var user = await links
            .Where(l => l.UserId == userId)
            .Join(database.Users, l => l.UserId, u => u.Id, (_, u) => new { u.Verified, u.ProfilePictureUrl })
            .SingleOrDefaultAsync();
        if (user is null)
        {
            return GoogleSignedIn.Refused(GoogleFailure.Unlinked);
        }

        if (!user.Verified)
        {
            return GoogleSignedIn.Refused(GoogleFailure.EmailNotVerified, userId);
        }

        var photo = GooglePhoto.Refresh(user.ProfilePictureUrl, identity.Picture);
        if (photo != user.ProfilePictureUrl)
        {
            await database.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u
                .SetProperty(e => e.ProfilePictureUrl, photo)
                .SetProperty(e => e.UpdatedAt, now)
                .SetProperty(e => e.UpdatedBy, userId));
        }

        var started = await StartSessionAsync(userId, browser, now);
        await transaction.CommitAsync();

        return new GoogleSignedIn(SessionStarted(started, now, "Signed in").Cookies);
    }

    private async Task<GoogleSignedIn> SignInUnlinkedAsync(GoogleIdentity identity, Browser browser)
    {
        var holders = database.Users.AsNoTracking().Where(u => u.Email == identity.Email && u.Verified);
        if (await holders.Select(u => (Guid?)u.Id).SingleOrDefaultAsync() is not { } userId)
        {
            return GoogleSignedIn.SignUpFirst;
        }

        if (!identity.HasTrustedEmail)
        {
            return GoogleSignedIn.Refused(GoogleFailure.EmailInUse, userId);
        }

        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(userId);
        if (await holders.SingleOrDefaultAsync(u => u.Id == userId) is not { } user)
        {
            return GoogleSignedIn.Refused(GoogleFailure.Unlinked);
        }

        var linked = new GoogleLinked(userId, now, browser.UserAgent, user.TimeZone);
        if (await LinkGoogleAsync(identity, linked) is { } lost)
        {
            return GoogleSignedIn.Refused(lost, userId);
        }

        var started = await StartSessionAsync(userId, browser, now);
        await transaction.CommitAsync();

        _log.GoogleLinked(userId);
        return new GoogleSignedIn(SessionStarted(started, now, "Signed in").Cookies);
    }

    private async Task<GoogleFailure?> LinkGoogleAsync(GoogleIdentity identity, GoogleLinked message)
    {
        database.ExternalLogins.Add(ExternalLogin.Google(message.UserId, identity.Subject, message.At));
        messages.Add(message);
        try
        {
            await database.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } violation)
        {
            return violation.ConstraintName == ExternalLogin.SubjectIndex
                ? GoogleFailure.IdentityLinked
                : GoogleFailure.UserLinked;
        }
    }

    public Task<AuthReply<bool>> CheckGoogleLinkAsync(Guid userId, Guid sessionId, string password) =>
        WithPasswordAsync(userId, sessionId, password, PasswordCheckedEndpoint.LinkGoogle, async (_, _) =>
            await GoogleLinkOf(userId).AnyAsync()
                ? Conflict(ErrorCodes.HasGoogleLink, AlreadyLinkedGoogle)
                : AuthReply.Of(ApiResponse<bool>.SuccessResponse(true)));

    public async Task<GoogleSignedIn> LinkWithGoogleAsync(
        GoogleFlowSession asked, GoogleIdentity identity, Browser browser)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(browser);

        if (identity.Email is not { Length: > 0 } googleEmail)
        {
            return GoogleSignedIn.Refused(GoogleFailure.UnusableEmail, asked.UserId);
        }

        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(asked.UserId);
        var live = await SessionsOf(browser)
            .Where(Session.ActiveAt(now))
            .AnyAsync(s => s.Id == asked.SessionId && s.UserId == asked.UserId);
        if (!live)
        {
            return GoogleSignedIn.Refused(GoogleFailure.SessionMismatch, asked.UserId);
        }

        if (await GoogleLinkOf(asked.UserId).AnyAsync())
        {
            return GoogleSignedIn.Refused(GoogleFailure.UserLinked, asked.UserId);
        }

        var timeZone = await database.Users.Where(u => u.Id == asked.UserId).Select(u => u.TimeZone).SingleAsync();
        var linked = new GoogleLinked(
            asked.UserId, now, browser.UserAgent, timeZone, MessageFacts.Mask(googleEmail));
        if (await LinkGoogleAsync(identity, linked) is { } lost)
        {
            return GoogleSignedIn.Refused(
                lost == GoogleFailure.IdentityLinked ? GoogleFailure.LinkedElsewhere : lost, asked.UserId);
        }

        await transaction.CommitAsync();

        _log.GoogleLinked(asked.UserId, asked.SessionId);
        return new GoogleSignedIn(AuthCookiesChange.None);
    }

    public async Task<AuthReply<UndoNeedsGoogleDto>> UnlinkGoogleAsync(Guid userId, Guid sessionId, string password)
    {
        if (!await HasPasswordAsync(userId))
        {
            return Conflict(ErrorCodes.NoPassword, GoogleIsOnlyWayIn).WithoutData<UndoNeedsGoogleDto>();
        }

        if (await UndoNeedsGoogleUntilAsync(userId) is { } unlinkableAt)
        {
            return AuthReply.Of(new ApiResponse<UndoNeedsGoogleDto>
            {
                Message = UndoNeedsGoogle,
                StatusCode = StatusCodes.Status409Conflict,
                Data = new UndoNeedsGoogleDto(unlinkableAt),
                Errors = [new ApiError(null, ErrorCodes.UndoNeedsGoogle, UndoNeedsGoogle)]
            });
        }

        var reply = await WithPasswordAsync(userId, sessionId, password, PasswordCheckedEndpoint.UnlinkGoogle, async (user, now) =>
        {
            if (await GoogleLinkOf(userId).ExecuteDeleteAsync() == 0)
            {
                return Conflict(ErrorCodes.NoGoogleLink, NotLinkedGoogle);
            }

            var ended = await EndAllAsync(userId, keep: sessionId, SessionEndReason.GoogleUnlinked, now);
            messages.Add(new GoogleUnlinked(userId, now, await UserAgentOfAsync(sessionId), user.TimeZone));
            await database.SaveChangesAsync();

            _log.GoogleUnlinked(userId, sessionId);
            LogEnded(userId, ended, SessionEndReason.GoogleUnlinked);
            return NoContent("Google unlinked", AuthCookiesChange.None);
        });
        return reply.WithoutData<UndoNeedsGoogleDto>();
    }

    private Task<DateTime?> UndoNeedsGoogleUntilAsync(Guid userId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        return database.AuthTokens
            .Where(t => t.UserId == userId && t.HadRecentPassword == false && t.ExpiresAt > now)
            .MaxAsync(t => (DateTime?)t.ExpiresAt);
    }

    public Task<bool> HasPasswordAsync(Guid userId) =>
        database.Users.AnyAsync(u => u.Id == userId && u.PasswordHash != null);

    public async Task<GoogleSignedIn> ConfirmWithGoogleAsync(
        GoogleFlowSession asked, GoogleIdentity identity, Browser browser)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(browser);

        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(asked.UserId);
        if (!await GoogleLinksOf(identity.Subject).AnyAsync(l => l.UserId == asked.UserId))
        {
            return GoogleSignedIn.Refused(GoogleFailure.WrongAccount, asked.UserId);
        }

        var started = await StartSessionAsync(asked.UserId, browser, now, googleConfirmedAt: now);
        if (started.Replaced?.Id != asked.SessionId)
        {
            return GoogleSignedIn.Refused(GoogleFailure.SessionMismatch, asked.UserId);
        }

        await transaction.CommitAsync();

        LogReplaced(started);
        _log.GoogleConfirmed(asked.UserId, started.Session.Id);
        return new GoogleSignedIn(SignedIn(started.Session, started.Refresh, now, "Confirmed").Cookies);
    }

    private async Task<StartedSession> StartSessionAsync(
        Guid userId, Browser browser, DateTime now, DateTime? googleConfirmedAt = null)
    {
        var replaced = await EndReplacedAsync(browser, now);
        var session = database.Sessions.Add(Session.Start(userId, browser.UserAgent, now)).Entity;
        session.GoogleConfirmedAt = googleConfirmedAt;
        var (refresh, _) = AddRefreshToken(session, now);
        await database.SaveChangesAsync();
        return new StartedSession(session, refresh, replaced);
    }

    private AuthReply<SignedInDto> SessionStarted(StartedSession started, DateTime now, string message)
    {
        LogReplaced(started);
        _log.SignInSucceeded(started.Session.UserId, started.Session.Id);
        meter.SignInAttempted(SignInResult.Succeeded);
        return SignedIn(started.Session, started.Refresh, now, message);
    }

    private void LogReplaced(StartedSession started)
    {
        if (started.Replaced is { } replaced)
        {
            _log.SessionEnded(replaced.UserId, replaced.Id, SessionEndReason.Replaced);
        }
    }

    private sealed record StartedSession(Session Session, string Refresh, Session? Replaced);

    public async Task<AuthReply<SignedInDto>> RefreshAsync(string? presented)
    {
        if (presented is null)
        {
            return RefreshRejected(RefreshRejection.MissingCookie, sessionId: null, AuthCookiesChange.None);
        }

        var hash = RefreshToken.Hash(presented);
        var token = await database.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash);
        if (token is null)
        {
            return RefreshRejected(RefreshRejection.UnknownToken, sessionId: null, AuthCookiesChange.Cleared);
        }

        var now = time.GetUtcNow().UtcDateTime;
        var session = await database.Sessions
            .Where(Session.ActiveAt(now))
            .SingleOrDefaultAsync(s => s.Id == token.SessionId && database.Users.Any(u => u.Id == s.UserId));
        if (session is null)
        {
            return RefreshRejected(RefreshRejection.SessionEnded, token.SessionId, AuthCookiesChange.Cleared);
        }

        if (token.RetiredAt is { } retiredAt)
        {
            return await RetiredAsync(token, session, retiredAt, now);
        }

        await using var transaction = await database.Database.BeginTransactionAsync();
        var stillActive = await database.Sessions
            .Where(s => s.Id == session.Id)
            .Where(Session.ActiveAt(now))
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.LastUsedAt, now));
        if (stillActive == 0)
        {
            await transaction.RollbackAsync();
            return RefreshRejected(RefreshRejection.SessionEnded, session.Id, AuthCookiesChange.Cleared);
        }

        var retired = await database.RefreshTokens
            .Where(t => t.Id == token.Id && t.RetiredAt == null)
            .ExecuteUpdateAsync(t => t.SetProperty(r => r.RetiredAt, now));
        if (retired == 0)
        {
            await transaction.RollbackAsync();
            var winnerRetiredAt = await database.RefreshTokens
                .Where(t => t.Id == token.Id)
                .Select(t => t.RetiredAt)
                .SingleAsync();
            return await RetiredAsync(token, session, winnerRetiredAt ?? now, now);
        }

        var (refresh, successor) = AddRefreshToken(session, now);
        await database.SaveChangesAsync();
        await transaction.CommitAsync();

        _log.SessionRefreshed(session.UserId, session.Id, successor.Id);
        meter.Refreshed(RefreshResult.Rotated);
        return SignedIn(session, refresh, now, "Refreshed");
    }

    public async Task<AuthReply<bool>> SignOutAsync(Guid userId, Guid sessionId)
    {
        await EndAsync(userId, sessionId, SessionEndReason.SignedOut, time.GetUtcNow().UtcDateTime);
        return NoContent("Signed out", AuthCookiesChange.Cleared);
    }

    public async Task<AuthReply<bool>> SignOutEverywhereAsync(Guid userId)
    {
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(userId);
        var ended = await EndAllAsync(
            userId, keep: null, SessionEndReason.SignedOutEverywhere, time.GetUtcNow().UtcDateTime);
        await transaction.CommitAsync();

        LogEnded(userId, ended, SessionEndReason.SignedOutEverywhere);
        return NoContent("Signed out everywhere", AuthCookiesChange.Cleared);
    }

    public Task<AuthReply<bool>> ChangePasswordAsync(Guid userId, Guid sessionId, ChangePasswordWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);

        return WithPasswordAsync(userId, sessionId, write.CurrentPassword, PasswordCheckedEndpoint.ChangePassword, async (user, now) =>
        {
            await SetPasswordInSessionAsync(
                user, sessionId, passwords.Hash(write.NewPassword), PasswordChangeHow.Changed, now);
            return NoContent("Password changed", AuthCookiesChange.None);
        },
        refuseFirst: async user =>
        {
            if (write.NewPassword == write.CurrentPassword)
            {
                return Invalid(new ApiError(
                    "newPassword", ErrorCodes.SameAsCurrent, "'newPassword' must differ from your current password."));
            }

            return await passwordPolicy.CheckAsync(write.NewPassword, user.Username, user.Email, "newPassword") is { } refused
                ? Invalid(refused)
                : null;
        });
    }

    public async Task<AuthReply<bool>> AddPasswordAsync(Guid userId, Guid sessionId, string newPassword)
    {
        ArgumentNullException.ThrowIfNull(newPassword);

        var user = await database.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return AuthReply.Of(NotAuthenticated.Response<bool>());
        }

        if (user.PasswordHash is not null)
        {
            return Conflict(ErrorCodes.HasPassword, AlreadyHasPassword);
        }

        if (await NewPasswordRefusedAsync(newPassword, user.Username, user.Email) is { } refused)
        {
            return refused;
        }

        var newHash = passwords.Hash(newPassword);
        return await WithGoogleConfirmationAsync(user, sessionId, async (_, now) =>
        {
            await SetPasswordInSessionAsync(user, sessionId, newHash, PasswordChangeHow.Added, now);
            return NoContent("Password added", AuthCookiesChange.None);
        });
    }

    private async Task SetPasswordInSessionAsync(
        User user, Guid sessionId, string newHash, PasswordChangeHow how, DateTime now)
    {
        await ReplacePasswordAsync(user.Id, newHash, now);
        var ended = await EndAllAsync(user.Id, keep: sessionId, SessionEndReason.PasswordChanged, now);
        messages.Add(new PasswordChanged(user.Id, how, now, await UserAgentOfAsync(sessionId), user.TimeZone));
        await database.SaveChangesAsync();

        _log.PasswordChanged(user.Id, sessionId);
        LogEnded(user.Id, ended, SessionEndReason.PasswordChanged);
    }

    private Task<string> UserAgentOfAsync(Guid sessionId) =>
        database.Sessions.Where(s => s.Id == sessionId).Select(s => s.UserAgent).SingleAsync();

    public Task<AuthReply<bool>> ChangeEmailAsync(Guid userId, Guid sessionId, ChangeEmailWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);

        return WithProofAsync(userId, sessionId, write.Password, PasswordCheckedEndpoint.ChangeEmail, async (user, now) =>
        {
            var newEmail = write.NewEmail;
            if (await VerifiedOwnerExistsAsync(userId, newEmail))
            {
                return EmailTaken("newEmail");
            }

            await database.TryLockUserAsync(userId);
            if (newEmail == user.Email)
            {
                await DeleteTokensAsync(userId, AuthTokenKind.ChangeEmail);
                return AuthReply.Of(ApiResponse<bool>.SuccessResponse(
                    true, "This is already your email. Any pending change is cancelled.", StatusCodes.Status202Accepted));
            }

            if (await ConfirmEmailSkipAsync(newEmail, now) is { } skipped)
            {
                _log.MessageSkipped(MessageType.ConfirmEmailChange, skipped, userId);
                return CheckNewEmail();
            }

            await DeleteTokensAsync(userId, AuthTokenKind.ChangeEmail);
            var (row, value) = AuthToken.Issue(
                userId, AuthTokenKind.ChangeEmail, AuthToken.ChangeEmailLifetime, now, newEmail);
            row.HadRecentPassword = await HadRecentPasswordAsync(userId, now);
            database.AuthTokens.Add(row);
            messages.Add(new ConfirmEmailChange(user.Username, newEmail) { Token = value });
            await database.SaveChangesAsync();
            return CheckNewEmail();
        });
    }

    private async Task<bool> HadRecentPasswordAsync(Guid userId, DateTime now)
    {
        var since = now - PasswordHistoryEntry.RecentWindow;
        return await HasPasswordAsync(userId)
            || await database.PasswordHistory.AnyAsync(h => h.UserId == userId && h.ReplacedAt >= since);
    }

    private async Task<string?> ConfirmEmailSkipAsync(string newEmail, DateTime now)
    {
        if (await AddressCap.NewAddressReachedAsync(database, newEmail, now))
        {
            return MessageSkip.AddressCapped;
        }

        return await SuppressedAsync(newEmail, MessageType.ConfirmEmailChange) ? MessageSkip.Suppressed : null;
    }

    public async Task<AuthReply<bool>> ConfirmEmailChangeAsync(string token, string? userAgent)
    {
        ArgumentNullException.ThrowIfNull(token);

        var hash = AuthToken.Hash(token);
        var now = time.GetUtcNow().UtcDateTime;
        var change = await database.AuthTokens
            .Where(t => t.TokenHash == hash && t.Kind == AuthTokenKind.ChangeEmail && t.ExpiresAt > now)
            .Select(t => new { t.UserId, NewEmail = t.Email!, t.HadRecentPassword })
            .SingleOrDefaultAsync();
        if (change is null)
        {
            return InvalidLink();
        }

        var (userId, newEmail) = (change.UserId, change.NewEmail);
        await using var transaction = await database.Database.BeginTransactionAsync();
        if (!await database.TryLockUserAsync(userId))
        {
            return InvalidLink();
        }

        if (await VerifiedOwnerExistsAsync(userId, newEmail))
        {
            return EmailTaken(field: null);
        }

        if (await database.AuthTokens.Where(t => t.TokenHash == hash && t.ExpiresAt > now).ExecuteDeleteAsync() != 1)
        {
            return InvalidLink();
        }

        var user = await database.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        await database.Users.Where(u => u.Id != userId && u.Email == newEmail && !u.Verified).ExecuteDeleteAsync();
        try
        {
            await database.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u
                .SetProperty(e => e.Email, newEmail)
                .SetProperty(e => e.UpdatedAt, now)
                .SetProperty(e => e.UpdatedBy, userId));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return EmailTaken(field: null);
        }
        await DeleteTokensAsync(userId, AuthTokenKind.Reset);
        var converted = await invites.ConvertAsync(userId);
        var (undo, value) = AuthToken.Issue(userId, AuthTokenKind.Undo, AuthToken.UndoLifetime, now, user.Email);
        undo.HadRecentPassword = change.HadRecentPassword;
        database.AuthTokens.Add(undo);
        messages.Add(new EmailChanged(user.Email, newEmail, now, userAgent, user.TimeZone, undo.UndoNeedsGoogle)
        {
            Token = value
        });
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        invites.LogConverted(converted);

        _log.EmailChanged(userId);
        return NoContent("Email changed", AuthCookiesChange.None);
    }

    public async Task<AuthReply<bool>> UndoEmailChangeAsync(string token, string recentPassword, string newPassword)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(recentPassword);
        ArgumentNullException.ThrowIfNull(newPassword);

        var now = time.GetUtcNow().UtcDateTime;
        if (await LiveUndoAsync(token, now) is not var (undo, user) || undo.UndoNeedsGoogle)
        {
            return InvalidLink();
        }

        if (user.PasswordHash is null)
        {
            return NoPassword("recentPassword");
        }

        if (!await ReserveGuessAsync(undo.Id, now))
        {
            return InvalidLink();
        }

        if (!await HadPasswordSinceAsync(user, undo.CreatedAt - PasswordHistoryEntry.RecentWindow, recentPassword))
        {
            return await WrongRecentPasswordAsync(user, undo.Id, now);
        }

        await database.AuthTokens
            .Where(t => t.Id == undo.Id)
            .ExecuteUpdateAsync(t => t.SetProperty(e => e.WrongPasswordCount, e => e.WrongPasswordCount - 1));
        if (await NewPasswordRefusedAsync(newPassword, user.Username, undo.Email!) is { } refused)
        {
            return refused;
        }

        return await RestoreEmailAsync(undo, user, passwords.Hash(newPassword), now) switch
        {
            UndoRefusal.LinkExpired => InvalidLink(),
            UndoRefusal.EmailTaken => EmailTaken(field: null),
            _ => NoContent("Email change undone", AuthCookiesChange.None)
        };
    }

    public async Task<AuthReply<Guid>> CheckGoogleUndoAsync(string token)
    {
        ArgumentNullException.ThrowIfNull(token);

        if (await LiveUndoAsync(token, time.GetUtcNow().UtcDateTime) is not var (undo, user) || !undo.UndoNeedsGoogle)
        {
            return InvalidLink().WithoutData<Guid>();
        }

        return await VerifiedOwnerExistsAsync(user.Id, undo.Email!)
            ? EmailTaken(field: null).WithoutData<Guid>()
            : AuthReply.Of(ApiResponse<Guid>.SuccessResponse(user.Id));
    }

    public async Task<GoogleSignedIn> UndoEmailChangeWithGoogleAsync(GoogleFlowUndo asked, GoogleIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(identity);

        var now = time.GetUtcNow().UtcDateTime;
        if (await LiveUndoAsync(asked.Token, now) is not var (undo, user) || !undo.UndoNeedsGoogle)
        {
            return GoogleSignedIn.Refused(GoogleFailure.UndoLinkExpired, asked.UserId);
        }

        if (!await GoogleLinksOf(identity.Subject).AnyAsync(l => l.UserId == user.Id))
        {
            return GoogleSignedIn.Refused(GoogleFailure.WrongAccount, user.Id);
        }

        return await RestoreEmailAsync(undo, user, newHash: null, now) switch
        {
            UndoRefusal.LinkExpired => GoogleSignedIn.Refused(GoogleFailure.UndoLinkExpired, user.Id),
            UndoRefusal.EmailTaken => GoogleSignedIn.Refused(GoogleFailure.OldEmailTaken, user.Id),
            _ => new GoogleSignedIn(AuthCookiesChange.None)
        };
    }

    private async Task<(AuthToken Undo, User User)?> LiveUndoAsync(string token, DateTime now)
    {
        var hash = AuthToken.Hash(token);
        var undo = await database.AuthTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == hash && t.Kind == AuthTokenKind.Undo && t.ExpiresAt > now);
        if (undo is null)
        {
            return null;
        }

        var user = await database.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == undo.UserId);
        return user is null ? null : (undo, user);
    }

    private enum UndoRefusal
    {
        LinkExpired,
        EmailTaken
    }

    private async Task<UndoRefusal?> RestoreEmailAsync(AuthToken undo, User user, string? newHash, DateTime now)
    {
        var (userId, restored) = (user.Id, undo.Email!);
        await using var transaction = await database.Database.BeginTransactionAsync();
        if (!await database.TryLockUserAsync(userId))
        {
            return UndoRefusal.LinkExpired;
        }

        if (await VerifiedOwnerExistsAsync(userId, restored))
        {
            return UndoRefusal.EmailTaken;
        }

        if (await database.AuthTokens.Where(t => t.Id == undo.Id && t.ExpiresAt > now).ExecuteDeleteAsync() != 1)
        {
            return UndoRefusal.LinkExpired;
        }

        var replacedEmail = await database.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync();
        await database.Users.Where(u => u.Id != userId && u.Email == restored && !u.Verified).ExecuteDeleteAsync();
        try
        {
            await database.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u
                .SetProperty(e => e.Email, restored)
                .SetProperty(e => e.FailedSignInCount, 0)
                .SetProperty(e => e.LastFailedSignInAt, (DateTime?)null)
                .SetProperty(e => e.SignInBlockedUntil, (DateTime?)null)
                .SetProperty(e => e.UpdatedAt, now)
                .SetProperty(e => e.UpdatedBy, userId));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return UndoRefusal.EmailTaken;
        }

        if (newHash is null)
        {
            await RemovePasswordAsync(userId);
        }
        else
        {
            await ReplacePasswordAsync(userId, newHash, now);
        }

        await database.ExternalLogins
            .Where(l => l.UserId == userId && l.LinkedAt >= undo.CreatedAt)
            .ExecuteDeleteAsync();
        await database.AuthTokens
            .Where(t => t.UserId == userId && t.Kind == AuthTokenKind.Undo && t.CreatedAt >= undo.CreatedAt)
            .ExecuteDeleteAsync();
        await DeleteTokensAsync(userId, AuthTokenKind.Reset, AuthTokenKind.ChangeEmail, AuthTokenKind.DeleteRequest);
        var ended = await EndAllAsync(userId, keep: null, SessionEndReason.EmailChangeUndone, now);
        var undoneBy = newHash is null ? EmailUndoneBy.Google
            : await GoogleLinkOf(userId).AnyAsync() ? EmailUndoneBy.PasswordWithGoogleLinked
            : EmailUndoneBy.Password;
        messages.Add(new EmailChangeUndone(replacedEmail, now, user.TimeZone, undoneBy));
        await database.SaveChangesAsync();
        await transaction.CommitAsync();

        _log.EmailChangeUndone(userId);
        LogEnded(userId, ended, SessionEndReason.EmailChangeUndone);
        return null;
    }

    private async Task RemovePasswordAsync(Guid userId)
    {
        await database.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(u => u.SetProperty(e => e.PasswordHash, (string?)null));
        await database.PasswordHistory.Where(h => h.UserId == userId).ExecuteDeleteAsync();
    }

    private async Task<bool> ReserveGuessAsync(Guid undoId, DateTime now) =>
        await database.AuthTokens
            .Where(t => t.Id == undoId && t.ExpiresAt > now && t.WrongPasswordCount < AuthToken.UndoWrongPasswordLimit)
            .ExecuteUpdateAsync(t => t.SetProperty(e => e.WrongPasswordCount, e => e.WrongPasswordCount + 1)) == 1;

    private async Task<bool> HadPasswordSinceAsync(User user, DateTime since, string password)
    {
        if (passwords.Verify(user, password).Matched)
        {
            return true;
        }

        var replaced = await database.PasswordHistory
            .Where(h => h.UserId == user.Id && h.ReplacedAt >= since)
            .Select(h => h.PasswordHash)
            .ToListAsync();
        return replaced.Any(oldHash => passwords.Matches(oldHash, password));
    }

    private async Task<AuthReply<bool>> WrongRecentPasswordAsync(User user, Guid undoId, DateTime now)
    {
        var blocked = await CountFailureAsync(user, now) is not null;
        await database.AuthTokens
            .Where(t => t.Id == undoId && t.WrongPasswordCount >= AuthToken.UndoWrongPasswordLimit)
            .ExecuteDeleteAsync();

        _log.PasswordCheckFailed(user.Id, blocked);
        meter.PasswordCheckFailed(PasswordCheckedEndpoint.UndoEmailChange, blocked);
        return Invalid(new ApiError("recentPassword", ErrorCodes.WrongPassword, "'recentPassword' is wrong."));
    }

    private Task<bool> VerifiedOwnerExistsAsync(Guid userId, string email) =>
        database.Users.AnyAsync(u => u.Id != userId && u.Email == email && u.Verified);

    private static AuthReply<bool> EmailTaken(string? field) =>
        AuthReply.Of(UserRules.AlreadyExists<bool>(
            [new ApiError(field, ErrorCodes.Duplicate, "A user with this email already exists.")]));

    private static AuthReply<bool> CheckNewEmail() =>
        AuthReply.Of(ApiResponse<bool>.SuccessResponse(
            true, "Check your new email for a link to confirm it.", StatusCodes.Status202Accepted));

    public Task<AuthReply<bool>> DeleteUserAsync(Guid userId, Guid sessionId, DeleteUserWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);

        return DeleteUserWithProofAsync(userId, sessionId, write.Password);
    }

    private async Task<AuthReply<bool>> DeleteUserWithProofAsync(Guid userId, Guid sessionId, string? password)
    {
        var reply = await WithProofAsync(userId, sessionId, password, PasswordCheckedEndpoint.DeleteUser, async (user, now) =>
        {
            var soleAdmin = await database.SoleAdminPlacesAsync(userId);
            if (soleAdmin.Any)
            {
                return AuthReply.Of(MemberLimits.Conflict<bool>(soleAdmin.Errors()));
            }

            await ScheduleDeletionAsync(user, sessionId, now);
            return NoContent("Deletion scheduled", AuthCookiesChange.Cleared);
        });
        erasures.Poke();
        return reply;
    }

    private async Task ScheduleDeletionAsync(User user, Guid? sessionId, DateTime now)
    {
        await DeleteTokensAsync(user.Id, AuthTokenKind.ChangeEmail, AuthTokenKind.DeleteRequest);
        var deletionDate = User.DeletionDateFrom(now);
        await database.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(u => u
            .SetProperty(e => e.DeletionDate, deletionDate)
            .SetProperty(e => e.UpdatedAt, now)
            .SetProperty(e => e.UpdatedBy, user.Id));
        var ended = await EndAllAsync(user.Id, keep: null, SessionEndReason.DeletionRequested, now);
        messages.Add(new DeletionScheduled(user.Id, deletionDate, user.TimeZone, NoPassword: user.PasswordHash is null));
        database.LedgerWrites.Add(LedgerWriteFor(user.Id, LedgerEventKind.Requested, deletionDate, now));
        await database.SaveChangesAsync();

        _log.DeletionRequested(user.Id, sessionId);
        LogEnded(user.Id, ended, SessionEndReason.DeletionRequested);
    }

    public async Task<ApiResponse<object?>> AskToDeleteAsync(string email)
    {
        ArgumentNullException.ThrowIfNull(email);

        await EmailVerifiedUserAsync(
            email,
            user => user?.DeletionDate is null ? MessageType.ConfirmDeletion : MessageType.DeletionScheduled,
            async (user, now) =>
            {
                if (user.DeletionDate is { } deletionDate)
                {
                    messages.Add(new DeletionScheduled(
                        user.Id, deletionDate, user.TimeZone, NoPassword: user.PasswordHash is null));
                    return;
                }

                messages.Add(new ConfirmDeletion(user.Id)
                {
                    Token = await ReissueTokenAsync(
                        user.Id, AuthTokenKind.DeleteRequest, AuthToken.DeleteRequestLifetime, now)
                });
            });
        return ApiResponse<object?>.SuccessResponse(null, CheckYourEmailForDeletion, StatusCodes.Status202Accepted);
    }

    public async Task<ApiResponse<DeleteRequestDto>> PreviewDeleteRequestAsync(string token)
    {
        ArgumentNullException.ThrowIfNull(token);

        var now = time.GetUtcNow().UtcDateTime;
        var user = await DeleteRequestUserAsync(AuthToken.Hash(token), now);
        if (user is null)
        {
            return ApiResponse<DeleteRequestDto>.ErrorResponse(
                "Invalid data", StatusCodes.Status400BadRequest, [InvalidTokenError()]);
        }

        return ApiResponse<DeleteRequestDto>.SuccessResponse(
            await DeletionFactsAsync(user.Id, user.Email, now), "Delete request found");
    }

    public async Task<ApiResponse<DeleteRequestDto>> PreviewDeletionAsync(Guid userId)
    {
        var email = await database.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync();
        return ApiResponse<DeleteRequestDto>.SuccessResponse(
            await DeletionFactsAsync(userId, email, time.GetUtcNow().UtcDateTime), "Deletion preview");
    }

    private async Task<DeleteRequestDto> DeletionFactsAsync(Guid userId, string email, DateTime now)
    {
        var soleAdmin = await database.SoleAdminPlacesAsync(userId);
        return new DeleteRequestDto(
            email,
            User.DeletionDateFrom(now),
            await database.SoleMemberWorkspacesAsync(userId),
            soleAdmin.Workspaces,
            soleAdmin.Boards);
    }

    public async Task<AuthReply<bool>> ConfirmDeleteRequestAsync(string token)
    {
        ArgumentNullException.ThrowIfNull(token);

        var hash = AuthToken.Hash(token);
        var now = time.GetUtcNow().UtcDateTime;
        var found = await DeleteRequestUserAsync(hash, now);
        if (found is null)
        {
            return InvalidLink();
        }

        await using var transaction = await database.Database.BeginTransactionAsync();
        if (!await database.TryLockUserAsync(found.Id))
        {
            return InvalidLink();
        }

        var user = await DeleteRequestUserAsync(hash, now);
        if (user is null)
        {
            return InvalidLink();
        }

        var soleAdmin = await database.SoleAdminPlacesAsync(user.Id);
        if (soleAdmin.Any)
        {
            return AuthReply.Of(MemberLimits.Conflict<bool>(soleAdmin.Errors()));
        }

        await database.AuthTokens.Where(t => t.TokenHash == hash).ExecuteDeleteAsync();
        await ScheduleDeletionAsync(user, sessionId: null, now);
        await transaction.CommitAsync();
        erasures.Poke();
        return NoContent("Deletion scheduled", AuthCookiesChange.None);
    }

    private Task<User?> DeleteRequestUserAsync(byte[] hash, DateTime now) =>
        database.AuthTokens
            .Where(t => t.TokenHash == hash && t.Kind == AuthTokenKind.DeleteRequest && t.ExpiresAt > now)
            .Join(database.Users, t => t.UserId, u => u.Id, (_, u) => u)
            .Where(u => u.DeletionDate == null)
            .AsNoTracking()
            .SingleOrDefaultAsync();

    public async Task<AuthReply<bool>> CancelDeletionAsync(Guid userId, Guid sessionId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(userId);
        var deletionDate = await database.Users
            .Where(u => u.Id == userId)
            .Select(u => u.DeletionDate)
            .SingleOrDefaultAsync();
        if (deletionDate is not { } cancelledDate)
        {
            return NoContent("Deletion cancelled", AuthCookiesChange.None);
        }

        await database.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(u => u
                .SetProperty(e => e.DeletionDate, (DateTime?)null)
                .SetProperty(e => e.UpdatedAt, now)
                .SetProperty(e => e.UpdatedBy, userId));
        database.LedgerWrites.Add(LedgerWriteFor(userId, LedgerEventKind.Cancelled, cancelledDate, now));
        await database.SaveChangesAsync();
        await transaction.CommitAsync();
        erasures.Poke();
        _log.DeletionCancelled(userId, sessionId);
        return NoContent("Deletion cancelled", AuthCookiesChange.None);
    }

    private static LedgerWrite LedgerWriteFor(Guid userId, LedgerEventKind kind, DateTime deletionDate, DateTime now) =>
        new() { UserId = userId, Kind = kind, DeletionDate = deletionDate, CreatedAt = now, NextAttemptAt = now };

    public async Task<ApiResponse<List<SessionDto>>> ListSessionsAsync(Guid userId, Guid currentSessionId)
    {
        var sessions = await database.Sessions
            .AsNoTracking()
            .Where(Session.ActiveAt(time.GetUtcNow().UtcDateTime))
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.LastUsedAt)
            .Select(s => new SessionDto(
                s.Id, s.CreatedAt, s.LastUsedAt, s.ExpiresAt, s.UserAgent, s.Id == currentSessionId))
            .ToListAsync();
        return ApiResponse<List<SessionDto>>.SuccessResponse(sessions, "Sessions retrieved");
    }

    public async Task<AuthReply<bool>> EndSessionAsync(Guid userId, Guid currentSessionId, Guid sessionId)
    {
        if (!await database.Sessions.AnyAsync(s => s.Id == sessionId && s.UserId == userId))
        {
            return AuthReply.Of(SessionNotFound(sessionId));
        }

        await EndAsync(userId, sessionId, SessionEndReason.EndedFromSessionList, time.GetUtcNow().UtcDateTime);
        return NoContent(
            "Session ended",
            sessionId == currentSessionId ? AuthCookiesChange.Cleared : AuthCookiesChange.None);
    }

    private async Task EndAsync(Guid userId, Guid sessionId, SessionEndReason reason, DateTime now)
    {
        if (await TryEndAsync(userId, sessionId, reason, now))
        {
            _log.SessionEnded(userId, sessionId, reason);
        }
    }

    private async Task<bool> TryEndAsync(Guid userId, Guid sessionId, SessionEndReason reason, DateTime now) =>
        await database.Sessions
            .Where(Session.ActiveAt(now))
            .Where(s => s.Id == sessionId && s.UserId == userId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.EndedAt, now)
                .SetProperty(e => e.EndReason, reason)) == 1;

    private async Task<Session?> EndReplacedAsync(Browser browser, DateTime now)
    {
        var session = await SessionsOf(browser).AsNoTracking().SingleOrDefaultAsync();
        return session is not null && await TryEndAsync(session.UserId, session.Id, SessionEndReason.Replaced, now)
            ? session
            : null;
    }

    private IQueryable<Session> SessionsOf(Browser browser)
    {
        if (browser.RefreshToken is not { } refreshToken)
        {
            return database.Sessions.Where(_ => false);
        }

        var hash = RefreshToken.Hash(refreshToken);
        return database.RefreshTokens
            .Where(t => t.TokenHash == hash)
            .Join(database.Sessions, t => t.SessionId, s => s.Id, (_, s) => s);
    }

    private async Task<List<Guid>> EndAllAsync(Guid userId, Guid? keep, SessionEndReason reason, DateTime now)
    {
        await database.Sessions
            .Where(Session.ActiveAt(now))
            .Where(s => s.UserId == userId && s.Id != keep)
            .ExecuteUpdateAsync(s => s
                .SetProperty(e => e.EndedAt, now)
                .SetProperty(e => e.EndReason, reason));
        return await database.Sessions
            .Where(s => s.UserId == userId && s.EndedAt == now && s.EndReason == reason)
            .Select(s => s.Id)
            .ToListAsync();
    }

    private void LogEnded(Guid userId, List<Guid> sessionIds, SessionEndReason reason)
    {
        foreach (var sessionId in sessionIds)
        {
            _log.SessionEnded(userId, sessionId, reason);
        }
    }

    public async Task<AuthReply<bool>> WithProofAsync(
        Guid userId,
        Guid sessionId,
        string? password,
        PasswordCheckedEndpoint endpoint,
        Func<User, DateTime, Task<AuthReply<bool>>> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!string.IsNullOrWhiteSpace(password))
        {
            return await WithPasswordAsync(userId, sessionId, password, endpoint, action);
        }

        var user = await database.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return AuthReply.Of(NotAuthenticated.Response<bool>());
        }

        return user.PasswordHash is null
            ? await WithGoogleConfirmationAsync(user, sessionId, action)
            : PasswordRequired(PasswordField(endpoint));
    }

    private async Task<AuthReply<bool>> WithGoogleConfirmationAsync(
        User user, Guid sessionId, Func<User, DateTime, Task<AuthReply<bool>>> action)
    {
        var now = time.GetUtcNow().UtcDateTime;
        await using var transaction = await database.Database.BeginTransactionAsync();
        await database.TryLockUserAsync(user.Id);
        if (!await GoogleConfirmation.TrySpendAsync(database, sessionId, now))
        {
            return Invalid(new ApiError(null, ErrorCodes.RequiresGoogleConfirmation, ConfirmFirst));
        }

        var reply = await action(user, now);
        if (reply.Response.Success)
        {
            await transaction.CommitAsync();
        }

        return reply;
    }

    private async Task<AuthReply<bool>> WithPasswordAsync(
        Guid userId,
        Guid sessionId,
        string password,
        PasswordCheckedEndpoint endpoint,
        Func<User, DateTime, Task<AuthReply<bool>>> action,
        Func<User, Task<AuthReply<bool>?>>? refuseFirst = null)
    {
        var user = await database.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return AuthReply.Of(NotAuthenticated.Response<bool>());
        }

        if (user.PasswordHash is null)
        {
            return NoPassword(PasswordField(endpoint));
        }

        var now = time.GetUtcNow().UtcDateTime;
        if (user.SignInBlockedUntil is { } runningBlock && SignInBlock.IsBlocked(user, now))
        {
            return PasswordCheckBlocked(userId, sessionId, endpoint, runningBlock - now);
        }

        var check = passwords.Verify(user, password);
        if (!check.Matched)
        {
            return await CountFailureAsync(user, now) is { } blockedUntil
                ? PasswordCheckBlocked(userId, sessionId, endpoint, blockedUntil - now)
                : PasswordCheckWrong(userId, sessionId, endpoint);
        }

        if (refuseFirst is not null && await refuseFirst(user) is { } refused)
        {
            return await ClearFailuresAsync(user, check, now)
                ? refused
                : await ClearLostAsync(userId, sessionId, endpoint, now);
        }

        await using var transaction = await database.Database.BeginTransactionAsync();
        if (!await ClearFailuresAsync(user, check, now))
        {
            return await ClearLostAsync(userId, sessionId, endpoint, now);
        }

        var reply = await action(user, now);
        await transaction.CommitAsync();
        return reply;
    }

    private async Task<AuthReply<bool>> ClearLostAsync(
        Guid userId, Guid sessionId, PasswordCheckedEndpoint endpoint, DateTime now)
    {
        var blockedUntil = await database.Users
            .Where(u => u.Id == userId)
            .Select(u => u.SignInBlockedUntil)
            .SingleOrDefaultAsync();
        return blockedUntil > now
            ? PasswordCheckBlocked(userId, sessionId, endpoint, blockedUntil.Value - now)
            : PasswordCheckWrong(userId, sessionId, endpoint);
    }

    private AuthReply<bool> PasswordCheckWrong(Guid userId, Guid sessionId, PasswordCheckedEndpoint endpoint)
    {
        _log.PasswordCheckFailed(userId, sessionId, blocked: false);
        meter.PasswordCheckFailed(endpoint, blocked: false);
        var field = PasswordField(endpoint);
        return Invalid(new ApiError(field, ErrorCodes.WrongPassword, $"'{field}' is wrong."));
    }

    private static string PasswordField(PasswordCheckedEndpoint endpoint) =>
        endpoint == PasswordCheckedEndpoint.ChangePassword ? "currentPassword" : "password";

    private static AuthReply<bool> PasswordRequired(string field) =>
        Invalid(new ApiError(field, ErrorCodes.Required, $"'{field}' is required."));

    private static AuthReply<bool> NoPassword(string field) =>
        Invalid(new ApiError(field, ErrorCodes.NoPassword, "This user has no password."));

    private AuthReply<bool> PasswordCheckBlocked(
        Guid userId, Guid sessionId, PasswordCheckedEndpoint endpoint, TimeSpan retryAfter)
    {
        _log.PasswordCheckFailed(userId, sessionId, blocked: true);
        meter.PasswordCheckFailed(endpoint, blocked: true);
        return new AuthReply<bool>(
            ApiResponse<bool>.ErrorResponse(
                TooManyWrongPasswords,
                StatusCodes.Status429TooManyRequests,
                [new ApiError(null, ErrorCodes.TooManyRequests, TooManyWrongPasswords)]),
            AuthCookiesChange.None,
            retryAfter);
    }

    private static AuthReply<bool> Invalid(ApiError error) =>
        AuthReply.Of(ApiResponse<bool>.ErrorResponse("Invalid data", StatusCodes.Status400BadRequest, [error]));

    private static AuthReply<bool> Conflict(string code, string message) =>
        AuthReply.Of(ApiResponse<bool>.ErrorResponse(
            message, StatusCodes.Status409Conflict, [new ApiError(null, code, message)]));

    private static ApiResponse<bool> SessionNotFound(Guid sessionId)
    {
        var message = $"Session {sessionId} does not exist.";
        return ApiResponse<bool>.ErrorResponse(
            message, StatusCodes.Status404NotFound, [new ApiError(null, ErrorCodes.NotFound, message)]);
    }

    private static AuthReply<bool> NoContent(string message, AuthCookiesChange cookie) =>
        new(ApiResponse<bool>.SuccessResponse(true, message, StatusCodes.Status204NoContent), cookie);

    private async Task<AuthReply<SignedInDto>> RetiredAsync(
        RefreshToken token, Session session, DateTime retiredAt, DateTime now)
    {
        if (now - retiredAt < RefreshToken.GraceWindow)
        {
            _log.RefreshSuperseded(session.UserId, session.Id);
            meter.Refreshed(RefreshResult.Superseded);
            return AuthReply.Of(ApiResponse<SignedInDto>.ErrorResponse(
                RefreshedElsewhere,
                StatusCodes.Status409Conflict,
                [new ApiError(null, ErrorCodes.RefreshSuperseded, RefreshedElsewhere)]));
        }

        _log.RefreshTokenReused(session.UserId, session.Id, token.Id);
        meter.Refreshed(RefreshResult.Reused);
        await EndAsync(session.UserId, session.Id, SessionEndReason.TokenReused, now);

        return new AuthReply<SignedInDto>(NotAuthenticated.Response<SignedInDto>(), AuthCookiesChange.Cleared);
    }

    private AuthReply<SignedInDto> RefreshRejected(string reason, Guid? sessionId, AuthCookiesChange cookie)
    {
        _log.RefreshRejected(reason, sessionId);
        meter.Refreshed(RefreshResult.Rejected);
        var code = reason == RefreshRejection.MissingCookie ? ErrorCodes.MissingRefreshCookie : ErrorCodes.NotAuthenticated;
        return new AuthReply<SignedInDto>(NotAuthenticated.Response<SignedInDto>(code), cookie);
    }

    private (string Value, RefreshToken Row) AddRefreshToken(Session session, DateTime now)
    {
        var (row, value) = RefreshToken.Issue(session.Id, now);
        database.RefreshTokens.Add(row);
        return (value, row);
    }

    private AuthReply<SignedInDto> SignedIn(Session session, string refresh, DateTime now, string message)
    {
        var token = tokens.Issue(session.UserId, session.Id);
        return new AuthReply<SignedInDto>(
            ApiResponse<SignedInDto>.SuccessResponse(new SignedInDto(token.ExpiresAt, session.ExpiresAt), message),
            AuthCookiesChange.SignedIn(token.Value, refresh, session.ExpiresAt - now));
    }

    private async Task<DateTime?> CountFailureAsync(User user, DateTime now)
    {
        while (true)
        {
            if (SignInBlock.IsBlocked(user, now))
            {
                return user.SignInBlockedUntil;
            }

            var (userId, readCount, readLastFailedAt) = (user.Id, user.FailedSignInCount, user.LastFailedSignInAt);
            var blockStarted = SignInBlock.RecordFailure(user, now);
            var (count, lastFailedAt, blockedUntil) = (user.FailedSignInCount, user.LastFailedSignInAt, user.SignInBlockedUntil);
            var recorded = await database.Users
                .Where(u => u.Id == userId && u.FailedSignInCount == readCount && u.LastFailedSignInAt == readLastFailedAt)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(e => e.FailedSignInCount, count)
                    .SetProperty(e => e.LastFailedSignInAt, lastFailedAt)
                    .SetProperty(e => e.SignInBlockedUntil, blockedUntil));
            if (recorded == 1)
            {
                if (blockStarted)
                {
                    _log.SignInBlockStarted(userId, count, blockedUntil!.Value);
                    meter.SignInBlockStarted();
                }

                return null;
            }

            if (await database.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId) is not { } reread)
            {
                return null;
            }

            user = reread;
        }
    }

    private async Task<bool> ClearFailuresAsync(User user, PasswordCheck check, DateTime now)
    {
        var (userId, checkedHash) = (user.Id, user.PasswordHash);
        var cleared = await database.Users
            .Where(u => u.Id == userId
                && u.PasswordHash == checkedHash
                && (u.SignInBlockedUntil == null || u.SignInBlockedUntil <= now))
            .ExecuteUpdateAsync(u => u
                .SetProperty(e => e.PasswordHash, check.HashToStore)
                .SetProperty(e => e.FailedSignInCount, 0)
                .SetProperty(e => e.LastFailedSignInAt, (DateTime?)null)
                .SetProperty(e => e.SignInBlockedUntil, (DateTime?)null));
        return cleared == 1;
    }

    private AuthReply<SignedInDto> Rejected(Guid? userId, SignInResult result)
    {
        _log.SignInFailed(userId, blocked: result == SignInResult.Blocked);
        meter.SignInAttempted(result);
        return AuthReply.Of(ApiResponse<SignedInDto>.ErrorResponse(
            IncorrectCredentials,
            401,
            [new ApiError(null, ErrorCodes.InvalidCredentials, IncorrectCredentials)]));
    }
}
