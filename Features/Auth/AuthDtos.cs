namespace Laneway.Api;

public record SignUpDto
(
    string? Username,
    string? Email,
    string? Password,
    string? FirstName,
    string? LastName,
    string? Language,
    string? TimeZone,
    DateOnly? TermsVersion,
    bool? AgeConfirmed,
    string? Location = null,
    string? PhoneNumber = null,
    string? Bio = null,
    Uri? ProfilePictureUrl = null
)
{
    public string? Username { get; init; } = Usernames.Normalize(Username);
    public string? Email { get; init; } = Emails.Normalize(Email);
    public string? Password { get; init; } = Passwords.Normalize(Password);
}

public record GoogleSignUpDto
(
    string? Email,
    string? Username,
    string? FirstName,
    string? LastName,
    string? Language,
    string? TimeZone,
    DateOnly? TermsVersion,
    bool? AgeConfirmed,
    bool? KeepPhoto = null
)
{
    public string? Email { get; init; } = Emails.Normalize(Email);
    public string? Username { get; init; } = Usernames.Normalize(Username);
}

public record GoogleSignUpPrefillDto(
    string Email, bool EmailTrusted, string? FirstName, string? LastName, Uri? PhotoUrl, string ReturnTo);

public record GoogleConfirmDto(GoogleReturnPlace? ReturnTo);

public record GoogleUndoDto(string? Token);

public record GoogleUrlDto(Uri Url);

public record UndoNeedsGoogleDto(DateTime UnlinkableAt);

public record SignInDto
(
    string? Email,
    string? Password
)
{
    public string? Email { get; init; } = Emails.Normalize(Email);
    public string? Password { get; init; } = Passwords.Normalize(Password);
}

public record ChangePasswordDto
(
    string? CurrentPassword,
    string? NewPassword
)
{
    public string? CurrentPassword { get; init; } = Passwords.Normalize(CurrentPassword);
    public string? NewPassword { get; init; } = Passwords.Normalize(NewPassword);
}

public record AddPasswordDto(string? NewPassword)
{
    public string? NewPassword { get; init; } = Passwords.Normalize(NewPassword);
}

public record CurrentPasswordDto(string? Password)
{
    public string? Password { get; init; } = Passwords.Normalize(Password);
}

public record ChangeEmailDto
(
    string? NewEmail,
    string? Password = null
)
{
    public string? Password { get; init; } = Passwords.Normalize(Password);
    public string? NewEmail { get; init; } = Emails.Normalize(NewEmail);
}

public record DeleteUserDto
(
    string? Password = null
)
{
    public string? Password { get; init; } = Passwords.Normalize(Password);
}

public record SignedInDto
(
    DateTime AccessTokenExpiresAt,
    DateTime SessionExpiresAt
);

public record VerifyEmailDto(string? Token);

public record ResendVerificationDto(string? Email)
{
    public string? Email { get; init; } = Emails.Normalize(Email);
}

public record ForgotPasswordDto(string? Email)
{
    public string? Email { get; init; } = Emails.Normalize(Email);
}

public record ResetPasswordDto(string? Token, string? NewPassword)
{
    public string? NewPassword { get; init; } = Passwords.Normalize(NewPassword);
}

public record ConfirmEmailChangeDto(string? Token);

public record DeleteRequestAskDto(string? Email)
{
    public string? Email { get; init; } = Emails.Normalize(Email);
}

public record DeleteRequestTokenDto(string? Token);

public record DeleteRequestDto(
    string Email,
    DateTime DeletionDate,
    List<PlaceDto> SoleMemberWorkspaces,
    List<PlaceDto> SoleAdminWorkspaces,
    List<PlaceDto> SoleAdminBoards);

public record UndoEmailChangeDto(string? Token, string? RecentPassword, string? NewPassword)
{
    public string? RecentPassword { get; init; } = Passwords.Normalize(RecentPassword);

    public string? NewPassword { get; init; } = Passwords.Normalize(NewPassword);
}

public record UsernameCheckDto(string? Username);

public record UsernameAvailabilityDto(bool Available);

public record SessionDto
(
    Guid Id,
    DateTime CreatedAt,
    DateTime LastUsedAt,
    DateTime ExpiresAt,
    string UserAgent,
    bool Current
);
