using System.Text.Json;

namespace Laneway.Api;

public enum GoogleFailure
{
    Cancelled,
    MissingFlow,
    ExpiredFlow,
    StateMismatch,
    GoogleError,
    GoogleUnavailable,
    WrongMetadata,
    ClientRefused,
    CodeRefused,
    MalformedIdToken,
    InvalidIssuer,
    InvalidAudience,
    InvalidAlgorithm,
    UnknownKey,
    InvalidSignature,
    ExpiredIdToken,
    NonceMismatch,
    Unlinked,
    EmailNotVerified,
    EmailInUse,
    IdentityLinked,
    UserLinked,
    LinkedElsewhere,
    WrongAccount,
    SessionMismatch,
    UnusableEmail,
    UndoLinkExpired,
    OldEmailTaken,
    MissingTicket,
    ExpiredTicket,
    TicketReplaced
}

public static class GoogleFailures
{
    public static string LogReason(this GoogleFailure failure) =>
        JsonNamingPolicy.CamelCase.ConvertName(failure.ToString());

    public static string MetricReason(this GoogleFailure failure) =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(failure.ToString());
}

public sealed class GoogleFlowException(GoogleFailure failure) : Exception($"The Google flow failed: {failure}.")
{
    public GoogleFailure Failure { get; } = failure;
}
