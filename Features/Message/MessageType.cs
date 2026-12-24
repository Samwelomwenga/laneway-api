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
    DataDownloaded
}

public enum MessageChannel
{
    Email
}
