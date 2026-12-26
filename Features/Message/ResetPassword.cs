using System.Text.Json.Serialization;

namespace Laneway.Api;

public enum ResetPasswordNote
{
    None,
    GoogleStaysLinked,
    AddsPassword
}

public sealed record ResetPassword(Guid UserId, string Username, ResetPasswordNote Note) : IMessage
{
    [JsonIgnore]
    public string Token { get; init; } = string.Empty;

    MessageType IMessage.Type => MessageType.ResetPassword;

    Guid? IMessage.UserId => UserId;

    string? IMessage.Address => null;

    string? IMessage.Secret => Token;
}
