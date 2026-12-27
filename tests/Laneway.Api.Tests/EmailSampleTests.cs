using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using Xunit;

namespace Laneway.Api.Tests;

public class EmailSampleTests
{
    private const string RewriteSamplesVariable = "UPDATE_EMAIL_SAMPLES";

    private static readonly AppLinks Links =
        new(Options.Create(new WebAppOptions { BaseUrl = "https://app.laneway.example" }));

    private const string SampleToken = "Zm9yLXRoZS1zYW1wbGUtb25seS1ub3QtYS1yZWFsLXRva2Vu";

    private static readonly DateTime At = new(2026, 10, 20, 11, 5, 0, DateTimeKind.Utc);

    public static TheoryData<string> Samples => [.. Rendered().Keys];

    [Fact]
    public void Every_type_has_a_sample()
    {
        var sampled = Rendered().Values.Select(sample => sample.Type).ToHashSet();

        Assert.All(Enum.GetValues<MessageType>(), type => Assert.Contains(type, sampled));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void A_rendered_email_matches_its_checked_in_sample(string name)
    {
        var body = Rendered()[name].Body;

        AssertSample($"{name}.html", EmailLayout.Html(body));
        AssertSample($"{name}.txt", EmailLayout.Text(body));
    }

    private static Dictionary<string, (MessageType Type, EmailBody Body)> Rendered() => new(StringComparer.Ordinal)
    {
        ["ConfirmDeletion"] = Render(new ConfirmDeletion(Guid.Empty) { Token = SampleToken }),
        ["ConfirmEmailChange"] = Render(new ConfirmEmailChange("ana-waweru", "jane.doe@gmail.com") { Token = SampleToken }),
        ["DataDownloaded"] = Render(new DataDownloaded(Guid.Empty, At, "Africa/Nairobi", NoPassword: false)),
        ["DataDownloaded-NoPassword"] = Render(new DataDownloaded(Guid.Empty, At, "Africa/Nairobi", NoPassword: true)),
        ["DeletionScheduled"] = Render(new DeletionScheduled(Guid.Empty, At, "Africa/Nairobi", NoPassword: false)),
        ["DeletionScheduled-NoPassword"] = Render(new DeletionScheduled(
            Guid.Empty, At, "Africa/Nairobi", NoPassword: true)),
        ["EmailChanged"] = Render(new EmailChanged(
            "ana@example.com",
            "jane.doe@gmail.com",
            At,
            "Mozilla/5.0 (X11; Linux x86_64; rv:131.0) Gecko/20100101 Firefox/131.0",
            "Africa/Nairobi")
        { Token = SampleToken }),
        ["EmailChanged-UndoWithGoogle"] = Render(new EmailChanged(
            "ana@example.com",
            "jane.doe@gmail.com",
            At,
            "Mozilla/5.0 (X11; Linux x86_64; rv:131.0) Gecko/20100101 Firefox/131.0",
            "Africa/Nairobi",
            UndoWithGoogle: true)
        { Token = SampleToken }),
        ["EmailChangeUndone"] = Render(new EmailChangeUndone("jane.doe@gmail.com", At, "Africa/Nairobi")),
        ["EmailChangeUndone-GoogleStaysLinked"] = Render(new EmailChangeUndone(
            "jane.doe@gmail.com", At, "Africa/Nairobi", EmailUndoneBy.PasswordWithGoogleLinked)),
        ["EmailChangeUndone-ByGoogle"] = Render(new EmailChangeUndone(
            "jane.doe@gmail.com", At, "Africa/Nairobi", EmailUndoneBy.Google)),
        ["GoogleLinked"] = Render(new GoogleLinked(
            Guid.Empty,
            At,
            "Mozilla/5.0 (X11; Linux x86_64; rv:131.0) Gecko/20100101 Firefox/131.0",
            "Africa/Nairobi")),
        ["GoogleLinked-FromSettings"] = Render(new GoogleLinked(
            Guid.Empty,
            At,
            "Mozilla/5.0 (X11; Linux x86_64; rv:131.0) Gecko/20100101 Firefox/131.0",
            "Africa/Nairobi",
            MaskedAddress: "j•••@g•••.com")),
        ["GoogleUnlinked"] = Render(new GoogleUnlinked(
            Guid.Empty,
            At,
            "Mozilla/5.0 (X11; Linux x86_64; rv:131.0) Gecko/20100101 Firefox/131.0",
            "Africa/Nairobi")),
        ["InviteSent"] = Render(new InviteSent(
            "jane.doe@gmail.com",
            Guid.Empty,
            "Ana\nWaweru-Kamau of the Long Valley Weavers Cooperative",
            "ana-waweru",
            InvitePlace.Board,
            "Q4 <launch>\u202E\"plan\"\u0007")
        { UnsubscribeToken = SampleToken }),
        ["PasswordChanged-Changed"] = Render(new PasswordChanged(
            Guid.Empty,
            PasswordChangeHow.Changed,
            At,
            "Mozilla/5.0 (X11; Linux x86_64; rv:131.0) Gecko/20100101 Firefox/131.0",
            "Africa/Nairobi")),
        ["PasswordChanged-Reset"] = Render(new PasswordChanged(
            Guid.Empty, PasswordChangeHow.Reset, At, UserAgent: null, "Africa/Nairobi")),
        ["PasswordChanged-AddedByReset"] = Render(new PasswordChanged(
            Guid.Empty, PasswordChangeHow.AddedByReset, At, UserAgent: null, "Africa/Nairobi")),
        ["PasswordChanged-Added"] = Render(new PasswordChanged(
            Guid.Empty,
            PasswordChangeHow.Added,
            At,
            "Mozilla/5.0 (X11; Linux x86_64; rv:131.0) Gecko/20100101 Firefox/131.0",
            "Africa/Nairobi")),
        ["ResetPassword"] = Render(new ResetPassword(Guid.Empty, "ana-waweru", ResetPasswordNote.None) { Token = SampleToken }),
        ["ResetPassword-GoogleStaysLinked"] = Render(new ResetPassword(
            Guid.Empty, "ana-waweru", ResetPasswordNote.GoogleStaysLinked)
        { Token = SampleToken }),
        ["ResetPassword-AddsPassword"] = Render(new ResetPassword(
            Guid.Empty, "ana-waweru", ResetPasswordNote.AddsPassword)
        { Token = SampleToken }),
        ["VerifyEmail"] = Render(new VerifyEmail(Guid.Empty) { Token = SampleToken })
    };

    private static (MessageType, EmailBody) Render(IMessage message) =>
        (message.Type, EmailTemplates.Render(message.Type, MessageBodies.Of(message), message.Secret, Links));

    private static void AssertSample(string file, string rendered)
    {
        var path = Path.Combine(SampleFolder(), file);
        if (Environment.GetEnvironmentVariable(RewriteSamplesVariable) == "1")
        {
            File.WriteAllText(path, rendered);
            return;
        }

        Assert.True(File.Exists(path), $"{file} is missing. Run with {RewriteSamplesVariable}=1 to write it.");
        Assert.Equal(File.ReadAllText(path), rendered);
    }

    private static string SampleFolder([CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "EmailSamples");
}
