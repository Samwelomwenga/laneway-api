using FluentValidation.Results;
using Xunit;

namespace Laneway.Api.Tests;

public class SignUpTermsRuleTests
{
    [Fact]
    public void A_sign_up_with_the_current_terms_and_age_confirmed_is_valid()
    {
        Assert.Empty(Validate(new DateOnly(2026, 12, 23), ageConfirmed: true));
    }

    [Theory]
    [InlineData(false, true, "TermsVersion")]
    [InlineData(true, null, "AgeConfirmed")]
    [InlineData(true, false, "AgeConfirmed")]
    public void A_sign_up_without_the_terms_or_the_age_confirmed_is_required(
        bool termsSent, bool? ageConfirmed, string field)
    {
        var failure = Assert.Single(Validate(termsSent ? new DateOnly(2026, 12, 23) : null, ageConfirmed));

        Assert.Equal((field, ErrorCodes.Required), (failure.PropertyName, failure.ErrorCode));
    }

    [Theory]
    [InlineData(2026, 12, 22)]
    [InlineData(2027, 1, 1)]
    public void A_terms_version_that_isnt_current_is_staleTerms(int year, int month, int day)
    {
        var failure = Assert.Single(Validate(new DateOnly(year, month, day), ageConfirmed: true));

        Assert.Equal(("TermsVersion", ErrorCodes.StaleTerms), (failure.PropertyName, failure.ErrorCode));
    }

    private static List<ValidationFailure> Validate(DateOnly? termsVersion, bool? ageConfirmed) =>
        new SignUpDtoValidator().Validate(new SignUpDto(
            "ana-waweru", "ana@example.com", "plum tractor ocean", "Ana", "Waweru", "en-US", "UTC",
            termsVersion, ageConfirmed)).Errors;
}
