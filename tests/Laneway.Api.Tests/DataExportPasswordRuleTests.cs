using Xunit;

namespace Laneway.Api.Tests;

public class DataExportPasswordRuleTests
{
    [Fact]
    public void A_missing_password_is_required()
    {
        var failure = Assert.Single(new DataExportDtoValidator().Validate(new DataExportDto(null)).Errors);

        Assert.Equal(("Password", ErrorCodes.Required), (failure.PropertyName, failure.ErrorCode));
    }

    [Fact]
    public void A_password_over_the_maximum_is_tooLong()
    {
        var failure = Assert.Single(new DataExportDtoValidator()
            .Validate(new DataExportDto(new string('a', Passwords.MaximumLength + 1))).Errors);

        Assert.Equal(("Password", ErrorCodes.TooLong), (failure.PropertyName, failure.ErrorCode));
    }
}
