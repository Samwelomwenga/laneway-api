using Microsoft.Extensions.Options;

namespace Laneway.Api;

public static class AppRoutes
{
    public const string ForgotPassword = "/forgot-password";

    public const string VerifyEmail = "/verify-email";

    public const string ResetPassword = "/reset-password";

    public const string ConfirmEmailChange = "/confirm-email-change";

    public const string UndoEmailChange = "/undo-email-change";

    public const string SignIn = "/sign-in";

    public const string SignUp = "/sign-up";

    public const string GoogleSignUp = "/sign-up/google";

    public const string ProfileSettings = "/settings/profile";

    public const string EmailSettings = "/settings/email";

    public const string PasswordSettings = "/settings/password";

    public const string LeaveSettings = "/settings/leave";

    public const string GateScreens = "/";

    public const string UnsubscribeInvites = "/unsubscribe-invites";

    public const string ConfirmDeletion = "/delete-account/confirm";
}

public sealed class AppLinks(IOptions<WebAppOptions> options)
{
    public Uri To(string route) => new($"{options.Value.BaseUrl}{route}");

    /// <summary>
    /// The page the flow came from, or the sign-in page for no flow. An undo that can try again gets its link's token
    /// back in the fragment, because the page kept no copy.
    /// </summary>
    public Uri ToGoogleError(GoogleFlow? flow, string googleError, bool canRetry = true)
    {
        var fragment = canRetry && flow?.Undo is { } undo ? UndoWithGoogleFragment(undo.Token) : string.Empty;
        return To($"{flow?.ErrorPage() ?? AppRoutes.SignIn}?googleError={googleError}{fragment}");
    }

    public Uri ToUndoWithGoogle(string token) => To(AppRoutes.UndoEmailChange + UndoWithGoogleFragment(token));

    public Uri To(string route, string token) => To(route, "token", token);

    public Uri To(string route, string name, string value) =>
        new($"{options.Value.BaseUrl}{route}#{name}={Uri.EscapeDataString(value)}");

    private static string UndoWithGoogleFragment(string token) =>
        $"#token={Uri.EscapeDataString(token)}&proof=google";
}
