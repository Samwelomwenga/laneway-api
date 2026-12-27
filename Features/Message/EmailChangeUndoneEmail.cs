namespace Laneway.Api;

public static class EmailChangeUndoneEmail
{
    public static EmailBody Render(EmailChangeUndone message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var undone =
            $"The change of your Laneway email to this address was undone on {MessageFacts.When(message.At, message.TimeZone)}";
        return new EmailBody(
            "Your Laneway email change was undone",
            [
                .. Paragraphs(undone, message.By).Select(text => new Paragraph(text)),
                new Footnote(EmailLayout.AccountFooter)
            ]);
    }

    private static string[] Paragraphs(string undone, EmailUndoneBy by)
    {
        var passwordChanged = $"{undone}, and your password was changed.";
        const string knewPassword =
            "Whoever did it could read your old email and knew a password you used on Laneway recently. "
            + "If this wasn't you, stop using that password anywhere else.";
        return by switch
        {
            EmailUndoneBy.Google =>
            [
                $"{undone}.",
                "Whoever did it could read your old email and use the Google account linked to Laneway.",
                "Any password added since the change no longer works."
            ],
            EmailUndoneBy.PasswordWithGoogleLinked =>
            [
                passwordChanged,
                knewPassword,
                "Google is linked to this account, and undoing the change doesn't unlink it. If you didn't link it, unlink it in settings after you sign in."
            ],
            _ => [passwordChanged, knewPassword]
        };
    }
}
