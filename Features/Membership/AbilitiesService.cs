namespace Laneway.Api;

public interface IAbilitiesService
{
    Task<ApiResponse<AbilitiesDto>> OnBoardAsync(Guid boardId);
    Task<ApiResponse<AbilitiesDto>> InWorkspaceAsync(Guid workspaceId);
}

public class AbilitiesService : IAbilitiesService
{
    private readonly Actor _actor;
    private readonly Readable _readable;

    public AbilitiesService(Actor actor, Readable readable)
    {
        _actor = actor;
        _readable = readable;
    }

    public async Task<ApiResponse<AbilitiesDto>> OnBoardAsync(Guid boardId)
    {
        var access = await _readable.BoardAsync(boardId, _actor.Id);
        if (_readable.ReadDenies(access, AccessTarget.Board, boardId, _actor.Id, out ApiResponse<AbilitiesDto>? denied))
        {
            return denied;
        }

        var abilities = Abilities.ForBoard(access.Standing, access.Target.ArchivedAt != null, _actor.Id);
        return ApiResponse<AbilitiesDto>.SuccessResponse(abilities, "Abilities retrieved successfully");
    }

    public async Task<ApiResponse<AbilitiesDto>> InWorkspaceAsync(Guid workspaceId)
    {
        var access = await _readable.WorkspaceAsync(workspaceId, _actor.Id);
        if (_readable.ReadDenies(access, AccessTarget.Workspace, workspaceId, _actor.Id, out ApiResponse<AbilitiesDto>? denied))
        {
            return denied;
        }

        var abilities = Abilities.ForWorkspace(access.Standing, _actor.Id);
        return ApiResponse<AbilitiesDto>.SuccessResponse(abilities, "Abilities retrieved successfully");
    }
}
