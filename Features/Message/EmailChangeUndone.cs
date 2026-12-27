namespace Laneway.Api;

public enum EmailUndoneBy
{
    Password,
    PasswordWithGoogleLinked,
    Google
}

public sealed record EmailChangeUndone(
    string ReplacedEmail, DateTime At, string TimeZone, EmailUndoneBy By = EmailUndoneBy.Password) : IMessage
{
    MessageType IMessage.Type => MessageType.EmailChangeUndone;

    Guid? IMessage.UserId => null;

    string? IMessage.Address => ReplacedEmail;

    string? IMessage.Secret => null;
}
