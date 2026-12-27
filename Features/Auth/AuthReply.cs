namespace Laneway.Api;

public sealed record AuthReply<T>(ApiResponse<T> Response, AuthCookiesChange Cookies, TimeSpan? RetryAfter = null)
{
    /// <summary>The same reply for a route with another data type. It drops the data.</summary>
    public AuthReply<TOther> WithoutData<TOther>() => new(
        new ApiResponse<TOther>
        {
            Success = Response.Success,
            Message = Response.Message,
            StatusCode = Response.StatusCode,
            Errors = Response.Errors
        },
        Cookies,
        RetryAfter);
}

public static class AuthReply
{
    public static AuthReply<T> Of<T>(ApiResponse<T> response) => new(response, AuthCookiesChange.None);
}
