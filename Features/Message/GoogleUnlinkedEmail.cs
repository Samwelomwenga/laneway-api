namespace Laneway.Api;

public static class GoogleUnlinkedEmail
{
    public static EmailBody Render(GoogleUnlinked message, AppLinks links)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(links);

        var when = MessageFacts.When(message.At, message.TimeZone);
        var (browser, system) = MessageFacts.Browser(message.UserAgent ?? string.Empty);
        return new EmailBody(
            "Google was unlinked from your Laneway account",
            [
                new Paragraph(
                    $"Google was unlinked from your Laneway account on {when} from {browser} on {system}. We signed you out everywhere else. You can still sign in with your password."),
                new Paragraph("If this wasn't you, someone knows your password. Reset it now:"),
                new ButtonLink("Reset your password", links.To(AppRoutes.ForgotPassword)),
                new Footnote(EmailLayout.AccountFooter)
            ]);
    }
}
