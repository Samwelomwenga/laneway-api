namespace Laneway.Api;

public static class GoogleLinkedEmail
{
    public static EmailBody Render(GoogleLinked message, AppLinks links)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(links);

        var when = MessageFacts.When(message.At, message.TimeZone);
        var (browser, system) = MessageFacts.Browser(message.UserAgent ?? string.Empty);
        return new EmailBody(
            "Google was linked to your Laneway account",
            [
                new Paragraph(
                    $"Someone signed in to Laneway with the Google account for this address on {when} from {browser} on {system}. We linked it, so it can sign in from now on."),
                new Paragraph(
                    "If this wasn't you, someone can use your Google account. Secure it with Google first, then reset your Laneway password. That signs everyone out."),
                new ButtonLink("Reset your password", links.To(AppRoutes.ForgotPassword)),
                new Footnote(EmailLayout.AccountFooter)
            ]);
    }
}
