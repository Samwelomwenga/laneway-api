namespace Laneway.Api;

/// <summary>
/// <see cref="MaskedAddress"/> is the Google account's masked email when the user linked it in settings, and null when a
/// Google sign-in linked it.
/// </summary>
public sealed record GoogleLinked(
    Guid UserId, DateTime At, string? UserAgent, string TimeZone, string? MaskedAddress = null) : IMessage
{
    MessageType IMessage.Type => MessageType.GoogleLinked;

    Guid? IMessage.UserId => UserId;

    string? IMessage.Address => null;

    string? IMessage.Secret => null;
}
