using System.Collections.Frozen;
using System.Reflection;

namespace Laneway.Api;

public static class ErrorCodes
{
    public const string Required = "required";
    public const string TooLong = "tooLong";
    public const string TooShort = "tooShort";
    public const string InvalidFormat = "invalidFormat";
    public const string Invalid = "invalid";
    public const string UnknownValue = "unknownValue";
    public const string OutOfRange = "outOfRange";
    public const string UnknownField = "unknownField";
    public const string RequiresDueDate = "requiresDueDate";
    public const string RequiresCards = "requiresCards";
    public const string StartAfterDue = "startAfterDue";
    public const string NotFound = "notFound";
    public const string Duplicate = "duplicate";
    public const string MutuallyExclusive = "mutuallyExclusive";
    public const string NotSibling = "notSibling";
    public const string NotAdjacent = "notAdjacent";
    public const string NotOnBoard = "notOnBoard";
    public const string NotOnCard = "notOnCard";
    public const string Archived = "archived";
    public const string NotArchived = "notArchived";
    public const string NotFinished = "notFinished";
    public const string NotEmpty = "notEmpty";
    public const string LimitReached = "limitReached";
    public const string TypeNotAllowed = "typeNotAllowed";
    public const string TooLarge = "tooLarge";
    public const string NotImage = "notImage";
    public const string NotAuthor = "notAuthor";
    public const string InternalError = "internalError";
    public const string NotAuthenticated = "notAuthenticated";
    public const string MissingRefreshCookie = "missingRefreshCookie";
    public const string Forbidden = "forbidden";
    public const string InvalidCredentials = "invalidCredentials";
    public const string CommonPassword = "commonPassword";
    public const string ContainsContextWord = "containsContextWord";
    public const string BreachedPassword = "breachedPassword";
    public const string HttpsRequired = "httpsRequired";
    public const string RefreshSuperseded = "refreshSuperseded";
    public const string CsrfRejected = "csrfRejected";
    public const string WrongPassword = "wrongPassword";
    public const string NoPassword = "noPassword";
    public const string HasPassword = "hasPassword";
    public const string HasGoogleLink = "hasGoogleLink";
    public const string NoGoogleLink = "noGoogleLink";
    public const string UndoNeedsGoogle = "undoNeedsGoogle";
    public const string RequiresGoogleConfirmation = "requiresGoogleConfirmation";
    public const string SameAsCurrent = "sameAsCurrent";
    public const string TooManyRequests = "tooManyRequests";
    public const string RequiresBoardMember = "requiresBoardMember";
    public const string ReadOnlyRole = "readOnlyRole";
    public const string RequiresBoardAdmin = "requiresBoardAdmin";
    public const string AlreadyBoardMember = "alreadyBoardMember";
    public const string RequiresWorkspaceMember = "requiresWorkspaceMember";
    public const string RequiresWorkspaceAdmin = "requiresWorkspaceAdmin";
    public const string CommentingDisabled = "commentingDisabled";
    public const string LastAdmin = "lastAdmin";
    public const string LastMember = "lastMember";
    public const string InvalidToken = "invalidToken";
    public const string EmailNotVerified = "emailNotVerified";
    public const string GoogleUnavailable = "googleUnavailable";
    public const string NoGoogleSignUp = "noGoogleSignUp";
    public const string GoogleSignUpReplaced = "googleSignUpReplaced";
    public const string StaleTerms = "staleTerms";
    public const string TermsNotAccepted = "termsNotAccepted";
    public const string PendingDeletion = "pendingDeletion";
    public const string ExportsBusy = "exportsBusy";
    public const string TooManyExports = "tooManyExports";
    public const string ExportRunning = "exportRunning";

    public static FrozenSet<string> All { get; } = typeof(ErrorCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral)
        .Select(field => (string)field.GetRawConstantValue()!)
        .ToFrozenSet(StringComparer.Ordinal);
}
