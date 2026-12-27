namespace Laneway.Api;

public static class UserView
{
    public static UserDto Of(User user, PendingEmailChange? pending, DateTime? googleLinkedAt, DateTime? googleUnlinkableAt)
    {
        ArgumentNullException.ThrowIfNull(user);

        return new UserDto
        (
            user.Id,
            user.Username,
            user.Email,
            pending?.Email,
            pending?.ExpiresAt,
            user.DeletionDate,
            user.PasswordHash is not null,
            googleLinkedAt,
            googleUnlinkableAt,
            user.FirstName,
            user.LastName,
            user.PhoneNumber,
            user.Bio,
            user.Language,
            user.TimeZone,
            user.Location,
            user.ProfilePictureUrl,
            user.Accounts?.Select(AccountView.Of).ToList() ?? [],
            user.CreatedAt,
            user.UpdatedAt,
            user.CreatedBy,
            user.UpdatedBy
        );
    }

    public static UserSummaryDto SummaryOf(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return new UserSummaryDto
        (
            user.Id,
            user.Username,
            user.FirstName,
            user.LastName,
            user.ProfilePictureUrl,
            user.Bio
        );
    }
}

public sealed record PendingEmailChange(string Email, DateTime ExpiresAt);
