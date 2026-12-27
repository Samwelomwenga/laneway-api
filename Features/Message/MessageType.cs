namespace Laneway.Api;

public enum MessageType
{
    PasswordChanged,
    VerifyEmail,
    ResetPassword,
    ConfirmEmailChange,
    EmailChanged,
    EmailChangeUndone,
    InviteSent,
    DeletionScheduled,
    ConfirmDeletion,
    DataDownloaded,
    GoogleLinked
}

public enum MessageChannel
{
    Email
}
