namespace Laneway.Api;

public sealed record DataDownloaded(Guid UserId, DateTime At, string TimeZone) : IMessage
{
    MessageType IMessage.Type => MessageType.DataDownloaded;

    Guid? IMessage.UserId => UserId;

    string? IMessage.Address => null;

    string? IMessage.Secret => null;
}
