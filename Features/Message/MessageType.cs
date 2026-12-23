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
    ConfirmDeletion
}

public enum MessageChannel
{
    Email
}
