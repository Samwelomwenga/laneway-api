using FluentValidation;

namespace Laneway.Api;

public sealed class SignUpDtoValidator : AbstractValidator<SignUpDto>
{
    public SignUpDtoValidator()
    {
        RuleFor(x => x.Username).Username();
        RuleFor(x => x.Email).Required().MaxLength(FieldLimits.UserEmail);
        RuleFor(x => x.Password).NewPassword();
        RuleFor(x => x.FirstName).Required().MaxLength(FieldLimits.UserFirstName);
        RuleFor(x => x.LastName).Required().MaxLength(FieldLimits.UserLastName);
        RuleFor(x => x.PhoneNumber).MaxLength(FieldLimits.UserPhoneNumber);
        RuleFor(x => x.Bio).MaxLength(FieldLimits.UserBio);
        RuleFor(x => x.Language).Required().MaxLength(FieldLimits.UserLanguage);
        RuleFor(x => x.TimeZone).Required().MaxLength(FieldLimits.UserTimeZone);
        RuleFor(x => x.Location).MaxLength(FieldLimits.UserLocation);
        RuleFor(x => x.TermsVersion).Required().CurrentTerms();
        RuleFor(x => x.AgeConfirmed).Adult();
    }
}

public sealed class GoogleSignUpDtoValidator : AbstractValidator<GoogleSignUpDto>
{
    public GoogleSignUpDtoValidator()
    {
        RuleFor(x => x.Email).Required().MaxLength(FieldLimits.UserEmail);
        RuleFor(x => x.Username).Username();
        RuleFor(x => x.FirstName).Required().MaxLength(FieldLimits.UserFirstName);
        RuleFor(x => x.LastName).Required().MaxLength(FieldLimits.UserLastName);
        RuleFor(x => x.Language).Required().MaxLength(FieldLimits.UserLanguage);
        RuleFor(x => x.TimeZone).Required().MaxLength(FieldLimits.UserTimeZone);
        RuleFor(x => x.TermsVersion).Required().CurrentTerms();
        RuleFor(x => x.AgeConfirmed).Adult();
    }
}

public sealed class GoogleConfirmDtoValidator : AbstractValidator<GoogleConfirmDto>
{
    public GoogleConfirmDtoValidator()
    {
        RuleFor(x => x.ReturnTo).Required();
    }
}

public sealed class GoogleUndoDtoValidator : AbstractValidator<GoogleUndoDto>
{
    public GoogleUndoDtoValidator()
    {
        RuleFor(x => x.Token).Required();
    }
}

public sealed class VerifyEmailDtoValidator : AbstractValidator<VerifyEmailDto>
{
    public VerifyEmailDtoValidator()
    {
        RuleFor(x => x.Token).Required();
    }
}

public sealed class ResendVerificationDtoValidator : AbstractValidator<ResendVerificationDto>
{
    public ResendVerificationDtoValidator()
    {
        RuleFor(x => x.Email).Required().MaxLength(FieldLimits.UserEmail);
    }
}

public sealed class ForgotPasswordDtoValidator : AbstractValidator<ForgotPasswordDto>
{
    public ForgotPasswordDtoValidator()
    {
        RuleFor(x => x.Email).Required().MaxLength(FieldLimits.UserEmail);
    }
}

public sealed class DeleteRequestAskDtoValidator : AbstractValidator<DeleteRequestAskDto>
{
    public DeleteRequestAskDtoValidator()
    {
        RuleFor(x => x.Email).Required().MaxLength(FieldLimits.UserEmail);
    }
}

public sealed class DeleteRequestTokenDtoValidator : AbstractValidator<DeleteRequestTokenDto>
{
    public DeleteRequestTokenDtoValidator()
    {
        RuleFor(x => x.Token).Required();
    }
}

public sealed class ResetPasswordDtoValidator : AbstractValidator<ResetPasswordDto>
{
    public ResetPasswordDtoValidator()
    {
        RuleFor(x => x.Token).Required();
        RuleFor(x => x.NewPassword).Required().PasswordWithinMaximum();
    }
}

public sealed class ConfirmEmailChangeDtoValidator : AbstractValidator<ConfirmEmailChangeDto>
{
    public ConfirmEmailChangeDtoValidator()
    {
        RuleFor(x => x.Token).Required();
    }
}

public sealed class UndoEmailChangeDtoValidator : AbstractValidator<UndoEmailChangeDto>
{
    public UndoEmailChangeDtoValidator()
    {
        RuleFor(x => x.Token).Required();
        RuleFor(x => x.RecentPassword).Required().PasswordWithinMaximum();
        RuleFor(x => x.NewPassword).Required().PasswordWithinMaximum();
    }
}

public sealed class SignInDtoValidator : AbstractValidator<SignInDto>
{
    public SignInDtoValidator()
    {
        RuleFor(x => x.Email).Required();
        RuleFor(x => x.Password).Required().PasswordWithinMaximum();
    }
}

public sealed class ChangePasswordDtoValidator : AbstractValidator<ChangePasswordDto>
{
    public ChangePasswordDtoValidator()
    {
        RuleFor(x => x.CurrentPassword).Required().PasswordWithinMaximum();
        RuleFor(x => x.NewPassword).NewPassword();
    }
}

public sealed class AddPasswordDtoValidator : AbstractValidator<AddPasswordDto>
{
    public AddPasswordDtoValidator()
    {
        RuleFor(x => x.NewPassword).NewPassword();
    }
}

public sealed class CurrentPasswordDtoValidator : AbstractValidator<CurrentPasswordDto>
{
    public CurrentPasswordDtoValidator()
    {
        RuleFor(x => x.Password).Required().PasswordWithinMaximum();
    }
}

public sealed class ChangeEmailDtoValidator : AbstractValidator<ChangeEmailDto>
{
    public ChangeEmailDtoValidator()
    {
        RuleFor(x => x.Password).PasswordWithinMaximum();
        RuleFor(x => x.NewEmail).Required().MaxLength(FieldLimits.UserEmail);
    }
}

public sealed class DeleteUserDtoValidator : AbstractValidator<DeleteUserDto>
{
    public DeleteUserDtoValidator()
    {
        RuleFor(x => x.Password).PasswordWithinMaximum();
    }
}
