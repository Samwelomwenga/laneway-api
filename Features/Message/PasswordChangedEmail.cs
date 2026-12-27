namespace Laneway.Api;

public static class PasswordChangedEmail
{
    public static EmailBody Render(PasswordChanged message, AppLinks links)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(links);

        var when = MessageFacts.When(message.At, message.TimeZone);
        if (message.How == PasswordChangeHow.Reset)
        {
            return ByEmailedLink(
                "Your Laneway password was reset",
                $"Your password was reset on {when} using a link sent to this email. We signed you out everywhere.",
                links);
        }

        if (message.How == PasswordChangeHow.AddedByReset)
        {
            return ByEmailedLink(
                "A password was added to your Laneway account",
                $"A password was added on {when} using a link sent to this email. We signed you out everywhere. You can still sign in with Google.",
                links);
        }

        var (browser, system) = MessageFacts.Browser(message.UserAgent ?? string.Empty);
        return message.How == PasswordChangeHow.Added
            ? InSession(
                "A password was added to your Laneway account",
                $"A password was added on {when} from {browser} on {system}. We signed you out everywhere else. You can still sign in with Google.",
                links)
            : InSession(
                "Your Laneway password was changed",
                $"Your password was changed on {when} from {browser} on {system}. We signed you out everywhere else.",
                links);
    }

    private static EmailBody InSession(string subject, string opening, AppLinks links) =>
        new(
            subject,
            [
                new Paragraph(opening),
                new Paragraph("If this wasn't you, reset your password now:"),
                new ButtonLink("Reset your password", links.To(AppRoutes.ForgotPassword)),
                new Footnote(EmailLayout.AccountFooter)
            ]);

    private static EmailBody ByEmailedLink(string subject, string opening, AppLinks links) =>
        new(
            subject,
            [
                new Paragraph(opening),
                new Paragraph("If this wasn't you, someone can read your email. Secure it, then reset your password:"),
                new ButtonLink("Reset your password", links.To(AppRoutes.ForgotPassword)),
                new Footnote(EmailLayout.AccountFooter)
            ]);
}
