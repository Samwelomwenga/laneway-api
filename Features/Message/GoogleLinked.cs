namespace Laneway.Api;

public sealed record GoogleLinked(Guid UserId, DateTime At, string? UserAgent, string TimeZone) : IMessage
{
    MessageType IMessage.Type => MessageType.GoogleLinked;

    Guid? IMessage.UserId => UserId;

    string? IMessage.Address => null;

    string? IMessage.Secret => null;
}
