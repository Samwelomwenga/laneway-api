using FluentValidation;

namespace Laneway.Api;

public sealed class AcceptTermsDtoValidator : AbstractValidator<AcceptTermsDto>
{
    public AcceptTermsDtoValidator()
    {
        RuleFor(x => x.TermsVersion).Required().CurrentTerms();
    }
}
