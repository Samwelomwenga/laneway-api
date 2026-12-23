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
    DeletionScheduled
}

public enum MessageChannel
{
    Email
}
