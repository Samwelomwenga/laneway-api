using Microsoft.EntityFrameworkCore;

namespace Laneway.Api
{
    public interface IUserService
    {
        Task<ApiResponse<UserDto>> GetProfileAsync();
        Task<ApiResponse<UserDto>> UpdateProfileAsync(UpdateProfileDto updateProfileDto);
        Task<ApiResponse<UserSummaryDto>> GetSummaryAsync(Guid id);
    }

    public class UserService : IUserService
    {
        private readonly ApplicationDbContext _context;
        private readonly Actor _actor;
        private readonly ILogger _log;
        private readonly TimeProvider _time;

        public UserService(ApplicationDbContext context, Actor actor, ILoggerFactory loggers, TimeProvider time)
        {
            ArgumentNullException.ThrowIfNull(loggers);

            _context = context;
            _actor = actor;
            _time = time;
            _log = loggers.CreateLogger(AuthLog.Category);
        }

        public async Task<ApiResponse<UserDto>> GetProfileAsync()
        {
            var user = await ProfileAsync();
            if (user is null)
            {
                return ApiResponse<UserDto>.ErrorResponse("User not found", 404);
            }
            return ApiResponse<UserDto>.SuccessResponse(await ViewAsync(user), "Profile retrieved successfully", 200);
        }

        public async Task<ApiResponse<UserDto>> UpdateProfileAsync(UpdateProfileDto updateProfileDto)
        {
            var user = await ProfileAsync();
            if (user is null)
            {
                return ApiResponse<UserDto>.ErrorResponse("User not found", 404);
            }

            var errors = await UserRules.TakenAsync(_context, updateProfileDto.Username, email: null, exceptId: user.Id);
            if (errors.Count > 0)
            {
                return UserRules.AlreadyExists<UserDto>(errors);
            }

            var previousUsername = user.Username;
            user.Apply(updateProfileDto);
            _context.StampChange(user, _actor);

            await _context.SaveChangesAsync();
            if (user.Username != previousUsername)
            {
                _log.UsernameChanged(user.Id);
            }

            return ApiResponse<UserDto>.SuccessResponse(await ViewAsync(user), "Profile updated successfully", 200);
        }

        public async Task<ApiResponse<UserSummaryDto>> GetSummaryAsync(Guid id)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
            if (user is null)
            {
                return ApiResponse<UserSummaryDto>.ErrorResponse("User not found", 404);
            }
            return ApiResponse<UserSummaryDto>.SuccessResponse(
                UserView.SummaryOf(user), "User retrieved successfully", 200);
        }

        private async Task<UserDto> ViewAsync(User user)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            return UserView.Of(
                user,
                await PendingEmailChangeAsync(now),
                await GoogleLinkedAtAsync(),
                await PasswordTrust.GoogleUnlinkableAtAsync(_context, user.Id, now));
        }

        private Task<PendingEmailChange?> PendingEmailChangeAsync(DateTime now) =>
            _context.AuthTokens
                .Where(t => t.UserId == _actor.Id && t.Kind == AuthTokenKind.ChangeEmail && t.ExpiresAt > now)
                .Select(t => new PendingEmailChange(t.Email!, t.ExpiresAt))
                .FirstOrDefaultAsync();

        private Task<DateTime?> GoogleLinkedAtAsync() =>
            _context.ExternalLogins
                .Where(l => l.UserId == _actor.Id && l.Provider == ExternalLoginProvider.Google)
                .Select(l => (DateTime?)l.LinkedAt)
                .SingleOrDefaultAsync();

        private Task<User?> ProfileAsync() =>
            _context.Users
                .Include(u => u.Accounts)
                .FirstOrDefaultAsync(u => u.Id == _actor.Id);
    }
}
