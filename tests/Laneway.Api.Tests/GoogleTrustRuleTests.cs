using Xunit;

namespace Laneway.Api.Tests;

public class GoogleTrustRuleTests
{
    [Theory]
    [InlineData("ana@gmail.com", true, null, true)]
    [InlineData("Ana@Gmail.com", true, null, true)]
    [InlineData("ana@weavers.example", true, "weavers.example", true)]
    [InlineData("ana@weavers.example", true, null, false)]
    [InlineData("ana@weavers.example", true, "", false)]
    [InlineData("ana@notgmail.com", true, null, false)]
    [InlineData("ana@gmail.com.example", true, null, false)]
    [InlineData("ana@gmail.com", false, null, false)]
    [InlineData("ana@weavers.example", false, "weavers.example", false)]
    [InlineData(null, true, "weavers.example", false)]
    public void Google_vouches_only_for_a_verified_gmail_or_workspace_address(
        string? email, bool emailVerified, string? hostedDomain, bool trusted) =>
        Assert.Equal(trusted, new GoogleIdentity("google-sub-1", email, emailVerified, hostedDomain).HasTrustedEmail);
}
