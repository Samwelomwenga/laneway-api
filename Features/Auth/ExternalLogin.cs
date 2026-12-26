namespace Laneway.Api;

public enum ExternalLoginProvider
{
    Google
}

public class ExternalLogin
{
    public const string SubjectIndex = "IX_ExternalLogins_Provider_Subject";

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ExternalLoginProvider Provider { get; set; }
    public required string Subject { get; set; }
    public DateTime LinkedAt { get; set; }

    public static ExternalLogin Google(Guid userId, string subject, DateTime linkedAt) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Provider = ExternalLoginProvider.Google,
        Subject = subject,
        LinkedAt = linkedAt
    };
}
