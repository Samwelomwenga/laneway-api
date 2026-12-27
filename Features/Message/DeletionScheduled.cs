namespace Laneway.Api;

public sealed record DeletionScheduled(Guid UserId, DateTime DeletionDate, string TimeZone, bool NoPassword) : IMessage
{
    MessageType IMessage.Type => MessageType.DeletionScheduled;

    Guid? IMessage.UserId => UserId;

    string? IMessage.Address => null;

    string? IMessage.Secret => null;
}
