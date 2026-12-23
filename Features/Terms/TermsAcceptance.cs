namespace Laneway.Api;

public class TermsAcceptance
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateOnly TermsVersion { get; set; }
    public DateOnly PrivacyPolicyVersion { get; set; }
    public DateTime AcceptedAt { get; set; }

    public static TermsAcceptance Of(Guid userId, DateOnly termsVersion, DateTime acceptedAt) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        TermsVersion = termsVersion,
        PrivacyPolicyVersion = LegalVersions.PrivacyPolicy,
        AcceptedAt = acceptedAt
    };
}
