namespace Laneway.Api;

public static class GooglePhoto
{
    private const string Origin = "https://lh3.googleusercontent.com";

    /// <summary>The photo in Google's <c>picture</c> claim, or null when it isn't on Google's photo host.</summary>
    public static Uri? From(string? picture) =>
        Uri.TryCreate(picture, UriKind.Absolute, out var photo) && IsGoogles(photo) ? photo : null;

    /// <summary>
    /// The photo to store after a sign-in. Only one already on Google's host changes, so a photo the user
    /// removed stays removed.
    /// </summary>
    public static Uri? Refresh(Uri? stored, string? picture) =>
        IsGoogles(stored) ? From(picture) ?? stored : stored;

    private static bool IsGoogles(Uri? photo) =>
        photo is { IsAbsoluteUri: true } && photo.GetLeftPart(UriPartial.Authority) == Origin;
}
