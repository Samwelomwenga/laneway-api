namespace Laneway.Api;

public sealed record GoogleUnlinked(Guid UserId, DateTime At, string? UserAgent, string TimeZone) : IMessage
{
    MessageType IMessage.Type => MessageType.GoogleUnlinked;

    Guid? IMessage.UserId => UserId;

    string? IMessage.Address => null;

    string? IMessage.Secret => null;
}
