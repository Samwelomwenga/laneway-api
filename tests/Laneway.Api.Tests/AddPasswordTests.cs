using System.Net;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Laneway.Api.Tests;

public class AddPasswordTests : ApiTests
{
    private const string Firefox =
        "Mozilla/5.0 (X11; Linux x86_64; rv:131.0) Gecko/20100101 Firefox/131.0";

    private const string NewPassword = "quiet harbor lantern";

    public AddPasswordTests(TestStack stack) : base(stack)
    {
    }

    [Fact]
    public async Task Adding_a_password_signs_out_every_other_session_and_emails_the_user()
    {
        var other = SessionOf(await SignInForTokenAsync(TestUser.Password));
        await RemovePasswordAsync(ActorId);
        await LinkGoogleAsync(ActorId);
        await ConfirmWithGoogleAsync(ActorUser.SessionId);
        await FromDatabaseAsync(database => database.Sessions
            .Where(s => s.Id == ActorUser.SessionId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.UserAgent, Firefox)));

        using var response = await AddPasswordAsync(NewPassword);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var sessions = await FromDatabaseAsync(database => database.Sessions.AsNoTracking().ToDictionaryAsync(s => s.Id));
        Assert.Equal(SessionEndReason.PasswordChanged, sessions[other].EndReason);
        Assert.Null(sessions[ActorUser.SessionId].EndedAt);
        Assert.False(await FromDatabaseAsync(database => database.PasswordHistory.AnyAsync()));
        Assert.True(await FromDatabaseAsync(database => database.ExternalLogins.AnyAsync(l => l.UserId == ActorId)));

        var email = await AwaitEmailAsync(ActorUser.User.Email);
        Assert.Equal("A password was added to your Laneway account", email.Subject);
        Assert.Contains("from Firefox on Linux.", email.Text, StringComparison.Ordinal);

        var logged = Assert.Single(Logs(), log => log.Id.Name == "PasswordChanged");
        Assert.Equal(ActorId.ToString(), logged.GetStructuredStateValue("sub"));
        Assert.Equal(ActorUser.SessionId.ToString(), logged.GetStructuredStateValue("sid"));

        await SignInForTokenAsync(NewPassword);
    }

    [Fact]
    public async Task A_refusal_leaves_the_confirmation_for_the_next_try()
    {
        await RemovePasswordAsync(ActorId);
        await ConfirmWithGoogleAsync(ActorUser.SessionId);

        using (var forged = await SendWithTokenAsync(
            HttpMethod.Post, "/api/v1/auth/add-password", ActorUser.AccessToken, new { newPassword = NewPassword }))
        {
            Assert.Equal(ErrorCodes.CsrfRejected, Assert.Single(await forged.ReadErrors()).Code);
        }

        foreach (var (password, code) in new[]
        {
            ("short", ErrorCodes.TooShort),
            ($"{ActorUser.User.Username} lantern", ErrorCodes.ContainsContextWord)
        })
        {
            using var refused = await AddPasswordAsync(password);

            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            var error = Assert.Single(await refused.ReadErrors());
            Assert.Equal(("newPassword", code), (error.Field, error.Code));
        }

        using var added = await AddPasswordAsync(NewPassword);
        Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
    }

    [Fact]
    public async Task A_user_with_a_password_cannot_add_one()
    {
        await ConfirmWithGoogleAsync(ActorUser.SessionId);

        using var response = await AddPasswordAsync(NewPassword);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = Assert.Single(await response.ReadErrors());
        Assert.Equal((null, ErrorCodes.HasPassword), (error.Field, error.Code));
        await SignInForTokenAsync(TestUser.Password);
    }

    private async Task<HttpResponseMessage> AddPasswordAsync(string newPassword) =>
        await SendWithTokenAsync(
            HttpMethod.Post, "/api/v1/auth/add-password", ActorUser.AccessToken, new { newPassword }, BrowserHeaders());

    private async Task<string> SignInForTokenAsync(string password)
    {
        using var response = await SendFromBrowserAsync(
            "/api/v1/auth/sign-in", new { email = ActorUser.User.Email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return AuthCookieAssert.Access(response);
    }
}
