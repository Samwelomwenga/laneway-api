namespace Laneway.Api;

public static class PasswordChangedEmail
{
    private const string AddedSubject = "A password was added to your Laneway account";

    private const string NotYouInSession = "If this wasn't you, reset your password now:";

    private const string NotYouByLink =
        "If this wasn't you, someone can read your email. Secure it, then reset your password:";

    public static EmailBody Render(PasswordChanged message, AppLinks links)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(links);

        var when = MessageFacts.When(message.At, message.TimeZone);
        var (browser, system) = MessageFacts.Browser(message.UserAgent ?? string.Empty);
        var (subject, opening, notYou) = message.How switch
        {
            PasswordChangeHow.Changed => (
                "Your Laneway password was changed",
                $"Your password was changed on {when} from {browser} on {system}. We signed you out everywhere else.",
                NotYouInSession),
            PasswordChangeHow.Added => (
                AddedSubject,
                $"A password was added on {when} from {browser} on {system}. We signed you out everywhere else. You can still sign in with Google.",
                NotYouInSession),
            PasswordChangeHow.Reset => (
                "Your Laneway password was reset",
                $"Your password was reset on {when} using a link sent to this email. We signed you out everywhere.",
                NotYouByLink),
            PasswordChangeHow.AddedByReset => (
                AddedSubject,
                $"A password was added on {when} using a link sent to this email. We signed you out everywhere. You can still sign in with Google.",
                NotYouByLink),
            _ => throw new ArgumentOutOfRangeException(nameof(message), message.How, null)
        };
        return new EmailBody(
            subject,
            [
                new Paragraph(opening),
                new Paragraph(notYou),
                new ButtonLink("Reset your password", links.To(AppRoutes.ForgotPassword)),
                new Footnote(EmailLayout.AccountFooter)
            ]);
    }
}
