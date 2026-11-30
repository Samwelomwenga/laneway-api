namespace Laneway.Api;

public static class NotAuthenticated
{
    private const string SignInAgain = "Sign in again.";

    public static ApiResponse<T> Response<T>(string code = ErrorCodes.NotAuthenticated) =>
        ApiResponse<T>.ErrorResponse(
            SignInAgain,
            StatusCodes.Status401Unauthorized,
            [new ApiError(null, code, SignInAgain)]);
}
