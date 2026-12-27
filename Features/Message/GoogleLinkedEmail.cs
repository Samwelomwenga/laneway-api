namespace Laneway.Api;

public static class GoogleLinkedEmail
{
    public static EmailBody Render(GoogleLinked message, AppLinks links)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(links);

        var when = MessageFacts.When(message.At, message.TimeZone);
        var (browser, system) = MessageFacts.Browser(message.UserAgent ?? string.Empty);
        var (opening, notYou) = message.MaskedAddress is { } address
            ? (
                $"Google was linked to your Laneway account on {when} from {browser} on {system}. The Google account is {address}.",
                "If this wasn't you, someone knows your password. Reset it now, then sign in and unlink Google in settings. A reset alone doesn't unlink it.")
            : (
                $"Someone signed in to Laneway with the Google account for this address on {when} from {browser} on {system}. We linked it, so it can sign in from now on.",
                "If this wasn't you, someone can use your Google account. Secure it with Google first, then reset your Laneway password. That signs everyone out.");
        return new EmailBody(
            "Google was linked to your Laneway account",
            [
                new Paragraph(opening),
                new Paragraph(notYou),
                new ButtonLink("Reset your password", links.To(AppRoutes.ForgotPassword)),
                new Footnote(EmailLayout.AccountFooter)
            ]);
    }
}
