namespace Laneway.Api;

public static class DeletionScheduledEmail
{
    public static EmailBody Render(DeletionScheduled message, AppLinks links)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(links);

        var when = MessageFacts.When(message.DeletionDate, message.TimeZone);
        return new EmailBody(
            "Your Laneway account will be deleted",
            [
                new Paragraph(
                    $"You asked us to delete your Laneway account. We will delete it on {when}. We signed you out everywhere."),
                new Paragraph("Changed your mind? Sign in before then and cancel the deletion:"),
                new ButtonLink("Sign in to cancel", links.To(AppRoutes.SignIn)),
                new Paragraph(message.NoPassword
                    ? "If you didn't ask for this, secure your Google account, then sign in and cancel the deletion."
                    : "If you didn't ask for this, sign in, cancel the deletion, and change your password."),
                new Footnote(EmailLayout.AccountFooter)
            ]);
    }
}
