namespace Laneway.Api;

public sealed record SignUpWrite(NewUser User, string Password, DateOnly TermsVersion)
{
    public static SignUpWrite Of(SignUpDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new SignUpWrite(
            new NewUser(
                Writes.Required(dto.Username, "username"),
                Writes.Required(dto.Email, "email"),
                Writes.Required(dto.FirstName, "firstName"),
                Writes.Required(dto.LastName, "lastName"),
                dto.PhoneNumber,
                dto.Bio,
                Writes.Required(dto.Language, "language"),
                Writes.Required(dto.TimeZone, "timeZone"),
                dto.Location,
                dto.ProfilePictureUrl),
            Writes.Required(dto.Password, "password"),
            Writes.Required(dto.TermsVersion, "termsVersion"));
    }
}

public sealed record GoogleSignUpWrite(
    string ShownEmail,
    string Username,
    string FirstName,
    string LastName,
    string Language,
    string TimeZone,
    DateOnly TermsVersion,
    bool KeepPhoto)
{
    public static GoogleSignUpWrite Of(GoogleSignUpDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new GoogleSignUpWrite(
            Writes.Required(dto.Email, "email"),
            Writes.Required(dto.Username, "username"),
            Writes.Required(dto.FirstName, "firstName"),
            Writes.Required(dto.LastName, "lastName"),
            Writes.Required(dto.Language, "language"),
            Writes.Required(dto.TimeZone, "timeZone"),
            Writes.Required(dto.TermsVersion, "termsVersion"),
            dto.KeepPhoto ?? true);
    }

    public NewUser UserWith(string email, Uri? photo) => new(
        Username,
        email,
        FirstName,
        LastName,
        PhoneNumber: null,
        Bio: null,
        Language,
        TimeZone,
        Location: null,
        ProfilePictureUrl: KeepPhoto ? photo : null);
}

public sealed record SignInWrite(string Email, string Password)
{
    public static SignInWrite Of(SignInDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new SignInWrite(Writes.Required(dto.Email, "email"), Writes.Required(dto.Password, "password"));
    }
}

public sealed record ChangePasswordWrite(string CurrentPassword, string NewPassword)
{
    public static ChangePasswordWrite Of(ChangePasswordDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new ChangePasswordWrite(
            Writes.Required(dto.CurrentPassword, "currentPassword"), Writes.Required(dto.NewPassword, "newPassword"));
    }
}

public sealed record ChangeEmailWrite(string? Password, string NewEmail)
{
    public static ChangeEmailWrite Of(ChangeEmailDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new ChangeEmailWrite(dto.Password, Writes.Required(dto.NewEmail, "newEmail"));
    }
}

public sealed record DeleteUserWrite(string? Password)
{
    public static DeleteUserWrite Of(DeleteUserDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new DeleteUserWrite(dto.Password);
    }
}
