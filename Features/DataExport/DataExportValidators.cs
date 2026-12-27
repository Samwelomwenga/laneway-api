using FluentValidation;

namespace Laneway.Api;

public sealed class DataExportDtoValidator : AbstractValidator<DataExportDto>
{
    public DataExportDtoValidator()
    {
        RuleFor(x => x.Password).PasswordWithinMaximum();
    }
}
