namespace Laneway.Api;

public static class ConfirmDeletionEmail
{
    public static EmailBody Render(ConfirmDeletion message, AppLinks links)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(links);

        return new EmailBody(
            "Confirm you want to delete your Laneway account",
            [
                new Paragraph("Someone asked to delete the Laneway account for this address."),
                new Paragraph("If it was you, open the link within 1 hour to see what deletion removes and to confirm."),
                new ButtonLink("Review and confirm", links.To(AppRoutes.ConfirmDeletion, message.Token)),
                new Paragraph("If it wasn't you, ignore this email. Nothing happens unless someone uses the link."),
                new Footnote(EmailLayout.AccountFooter)
            ]);
    }
}
