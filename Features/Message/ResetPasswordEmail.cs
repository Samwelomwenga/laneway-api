namespace Laneway.Api;

public static class ResetPasswordEmail
{
    public static EmailBody Render(ResetPassword message, AppLinks links)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(links);

        return new EmailBody(
            "Reset your Laneway password",
            [
                new Paragraph($"Someone asked to reset the password for @{message.Username}."),
                new ButtonLink("Reset password", links.To(AppRoutes.ResetPassword, message.Token)),
                .. Notes(message.Note).Select(text => new Paragraph(text)),
                new Footnote(EmailLayout.AccountFooter)
            ]);
    }

    private static string[] Notes(ResetPasswordNote note)
    {
        const string ignore = "The link works for 1 hour. If it wasn't you, ignore this email.";
        const string unchanged = $"{ignore} Your password hasn't changed.";
        return note switch
        {
            ResetPasswordNote.GoogleStaysLinked =>
            [
                unchanged,
                "Google is linked to this account, and a reset doesn't unlink it. If you didn't link it, unlink it in settings after you sign in."
            ],
            ResetPasswordNote.AddsPassword =>
            [
                "You sign in with Google now. This link adds a password, and Google stays linked.",
                ignore
            ],
            _ => [unchanged]
        };
    }
}
