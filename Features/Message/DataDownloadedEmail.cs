namespace Laneway.Api;

public static class DataDownloadedEmail
{
    public static EmailBody Render(DataDownloaded message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return new EmailBody(
            "Your Laneway data was downloaded",
            [
                new Paragraph($"A download of your Laneway data started on {MessageFacts.When(message.At, message.TimeZone)}."),
                new Paragraph(message.NoPassword
                    ? "If this wasn't you, secure your Google account, then sign out everywhere in Laneway settings."
                    : "If this wasn't you, change your password now."),
                new Footnote(EmailLayout.AccountFooter)
            ]);
    }
}
