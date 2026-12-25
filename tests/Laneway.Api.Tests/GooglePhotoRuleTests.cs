using Xunit;

namespace Laneway.Api.Tests;

public class GooglePhotoRuleTests
{
    private const string Photo = "https://lh3.googleusercontent.com/a/ana=s96-c";

    private const string NewPhoto = "https://lh3.googleusercontent.com/a/ana-2=s96-c";

    [Theory]
    [InlineData(Photo, Photo)]
    [InlineData("https://LH3.googleusercontent.com:443/a/ana=s96-c", Photo)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("not a url", null)]
    [InlineData("/a/ana", null)]
    [InlineData("http://lh3.googleusercontent.com/a/ana", null)]
    [InlineData("https://photos.example/ana.png", null)]
    [InlineData("https://lh4.googleusercontent.com/a/ana", null)]
    [InlineData("https://lh3.googleusercontent.com.photos.example/a/ana", null)]
    [InlineData("https://lh3.googleusercontent.com@photos.example/a/ana", null)]
    [InlineData("https://ana@lh3.googleusercontent.com/a/ana", null)]
    [InlineData("https://lh3.googleusercontent.com:8443/a/ana", null)]
    public void Only_an_https_photo_on_googles_host_is_kept(string? picture, string? kept) =>
        Assert.Equal(kept, GooglePhoto.From(picture)?.AbsoluteUri);

    [Theory]
    [InlineData(Photo, NewPhoto, NewPhoto)]
    [InlineData(Photo, Photo, Photo)]
    [InlineData(Photo, null, Photo)]
    [InlineData(Photo, "https://photos.example/ana.png", Photo)]
    [InlineData(null, NewPhoto, null)]
    [InlineData("https://photos.example/ana.png", NewPhoto, "https://photos.example/ana.png")]
    [InlineData("ana.png", NewPhoto, "ana.png")]
    public void A_sign_in_replaces_only_a_photo_already_on_googles_host(string? stored, string? picture, string? after) =>
        Assert.Equal(
            after,
            GooglePhoto.Refresh(stored is null ? null : new Uri(stored, UriKind.RelativeOrAbsolute), picture)?.OriginalString);
}
