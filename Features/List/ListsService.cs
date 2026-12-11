using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public interface IListService
{
    Task<ApiResponse<ListDto>> CreateAsync(CreateListWrite write);
    Task<ApiResponse<ListDto>> UpdateAsync(Guid id, UpdateListWrite write);
    Task<ApiResponse<ListDto>> MoveAsync(Guid id, MoveListWrite write);
    Task<ApiResponse<bool>> SetArchivedAsync(Guid id, ArchivedWrite archived);
    Task<ApiResponse<bool>> DeleteAsync(Guid id);
    Task<ApiResponse<ListDto>> GetByIdAsync(Guid id);
    Task<ApiResponse<List<ListDto>>> GetAllAsync(Guid boardId, ListSearchDto searchDto);
}

public class ListService : IListService
{
    private readonly ApplicationDbContext _context;
    private readonly Actor _actor;
    private readonly Placements _placements;
    private readonly ArchiveGuard _archive;
    private readonly LabelMatching _labelMatching;
    private readonly BoardCaps _caps;
    private readonly ActivityWriter _activity;
    private readonly ActivityTree _tree;
    private readonly Readable _readable;

    public ListService(
        ApplicationDbContext context,
        Actor actor,
        Placements placements,
        ArchiveGuard archive,
        LabelMatching labelMatching,
        BoardCaps caps,
        ActivityWriter activity,
        ActivityTree tree,
        Readable readable)
    {
        _context = context;
        _actor = actor;
        _placements = placements;
        _archive = archive;
        _labelMatching = labelMatching;
        _caps = caps;
        _activity = activity;
        _tree = tree;
        _readable = readable;
    }

    public async Task<ApiResponse<ListDto>> CreateAsync(CreateListWrite write)
    {
        var boardId = write.BoardId;
        await using var transaction = await _context.Database.BeginTransactionAsync();

        var access = await _readable.BoardAsync(boardId, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.Board, boardId, _actor.Id, out ApiResponse<ListDto>? denied))
        {
            return denied;
        }

        var placed = await _placements.ResolveOnBoardAsync(boardId, Placement.Of(write), _actor.Id);
        if (placed.Errors.Count > 0)
        {
            return ReferenceErrors.Invalid<ListDto>(placed.Errors);
        }

        if (await _archive.OnBoardAsync(boardId) is { } archived)
        {
            return ArchiveErrors.NoCreate<ListDto>(archived, null, TreeItem.List);
        }

        if (await _caps.ExceededAsync(boardId, new BoardGrowth(Lists: 1)) is { } full)
        {
            return BoardCaps.Full<ListDto>(full);
        }

        var list = MapToEntity(write, _actor.Id, placed.Position);

        _context.Lists.Add(list);
        var chain = await _tree.BoardAsync(boardId);
        await _activity.AddAsync(
            ActivityType.CreateList,
            chain.PlaceOn(list.Id),
            actor => new CreateListData(actor, chain.Workspace, chain.Board, ListRef.Of(list)));
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        var listDto = ListView.Of(list);

        return ApiResponse<ListDto>.SuccessResponse(listDto, "List created successfully", 201);
    }

    public async Task<ApiResponse<ListDto>> UpdateAsync(Guid id, UpdateListWrite write)
    {
        var access = await _readable.ListAsync(id, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.List, id, _actor.Id, out ApiResponse<ListDto>? denied))
        {
            return denied;
        }

        var list = access.Target;

        if (await _archive.OnListAsync(id) is { } archived)
        {
            return ArchiveErrors.ReadOnly<ListDto>(archived, TreeItem.List);
        }

        list.Name = write.Name;
        list.Color = write.Color;
        _context.StampChange(list, _actor);

        var tracked = _context.Entry(list);
        if (tracked.Changed())
        {
            var old = ListFields.Changed(tracked);
            var chain = await _tree.BoardAsync(list.BoardId);
            await _activity.AddAsync(
                ActivityType.UpdateList,
                chain.PlaceOn(list.Id),
                actor => new UpdateListData(actor, chain.Workspace, chain.Board, ListRef.Of(list), old));
        }

        await _context.SaveChangesAsync();
        var listDto = ListView.Of(list);

        return ApiResponse<ListDto>.SuccessResponse(listDto, "List updated successfully", 200);
    }

    public async Task<ApiResponse<ListDto>> MoveAsync(Guid id, MoveListWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);

        var boardId = write.BoardId;
        await using var transaction = await _context.Database.BeginTransactionAsync();

        var access = await _readable.ListAsync(id, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.List, id, _actor.Id, out ApiResponse<ListDto>? denied))
        {
            return denied;
        }

        var target = await _readable.BoardAsync(boardId, _actor.Id);
        if (_readable.TargetDenies(target, BoardAction.Edit, "boardId", AccessTarget.Board, boardId, _actor.Id, out denied))
        {
            return denied;
        }

        var list = access.Target;
        var crossesBoards = boardId != list.BoardId;
        var placed = await _placements.ResolveMoveOnBoardAsync(list, boardId, Placement.Of(write), _actor.Id);
        if (placed.Errors.Count > 0)
        {
            return ReferenceErrors.Invalid<ListDto>(placed.Errors);
        }

        if (await _archive.OnListAsync(id) is { } readOnly)
        {
            return ArchiveErrors.ReadOnly<ListDto>(readOnly, TreeItem.List);
        }

        if (await _archive.OnBoardAsync(boardId) is { } archived)
        {
            return ArchiveErrors.NoCreate<ListDto>(archived, "boardId", TreeItem.List);
        }

        var createdLabels = new List<LabelRef>();
        if (crossesBoards)
        {
            var cards = await _context.Cards
                .Where(card => card.ListId == id)
                .Include(card => card.Labels)
                .ToListAsync();
            var growth = new BoardGrowth(
                Cards: cards.Count(card => card.ArchivedAt == null),
                Lists: 1,
                Labels: await _labelMatching.CountCreatedAsync(
                    cards.SelectMany(card => card.Labels).DistinctBy(label => label.Id), boardId));
            if (await _caps.ExceededAsync(boardId, growth) is { } full)
            {
                return BoardCaps.Full<ListDto>(full);
            }

            var matches = await _labelMatching.CarryToBoardAsync(cards, boardId);
            createdLabels.AddRange(matches.Where(match => match.Created).Select(match => LabelRef.Of(match.To)));
        }

        var leaving = list.BoardId;
        var wasAt = list.Position;
        list.BoardId = boardId;
        list.Position = placed.Position;
        _context.StampChange(list, _actor);

        if (_context.Entry(list).Changed())
        {
            var to = await _tree.BoardAsync(boardId);
            var origin = crossesBoards ? ListOrigin.Between(await _tree.BoardAsync(leaving), to) : null;
            await _activity.AddAsync(
                ActivityType.MoveList,
                new ActivityPlace(
                    WorkspaceId: to.Workspace.Id,
                    BoardId: to.Board.Id,
                    ListId: list.Id,
                    FromWorkspaceId: origin?.Workspace?.Id,
                    FromBoardId: origin?.Board.Id),
                actor => new MoveListData(
                    actor,
                    to.Workspace,
                    to.Board,
                    ListRef.Of(list),
                    new PositionChange(wasAt, list.Position),
                    origin,
                    createdLabels.Count > 0 ? createdLabels : null));
        }

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();
        var listDto = ListView.Of(list);

        return ApiResponse<ListDto>.SuccessResponse(listDto, "List moved successfully", 200);
    }

    public async Task<ApiResponse<bool>> SetArchivedAsync(Guid id, ArchivedWrite archived)
    {
        var access = await _readable.ListAsync(id, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.List, id, _actor.Id, out ApiResponse<bool>? denied))
        {
            return denied;
        }

        var list = access.Target;

        if (await _archive.OnBoardAsync(list.BoardId) is { } holder)
        {
            return ArchiveErrors.RestoreFirst<bool>(holder, TreeItem.List);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();

        if (list.ArchivedAt != null && !archived.Value)
        {
            var growth = new BoardGrowth(
                Cards: await _context.Cards.CountAsync(card => card.ListId == id && card.ArchivedAt == null),
                Lists: 1);
            if (await _caps.ExceededAsync(list.BoardId, growth) is { } full)
            {
                return BoardCaps.Full<bool>(full);
            }
        }

        var response = await _context.SetArchivedAsync(list, _actor, archived, "List", async archiving =>
        {
            var chain = await _tree.BoardAsync(list.BoardId);
            await _activity.AddAsync(
                archiving ? ActivityType.ArchiveList : ActivityType.RestoreList,
                chain.PlaceOn(list.Id),
                actor => new ArchiveListData(actor, chain.Workspace, chain.Board, ListRef.Of(list)));
        });
        await transaction.CommitAsync();

        return response;
    }

    public async Task<ApiResponse<bool>> DeleteAsync(Guid id)
    {
        var access = await _readable.ListAsync(id, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.List, id, _actor.Id, out ApiResponse<bool>? denied))
        {
            return denied;
        }

        var list = access.Target;

        if (await _archive.OnBoardAsync(list.BoardId) is { } archived)
        {
            return ArchiveErrors.ReadOnly<bool>(archived, TreeItem.List);
        }

        if (list.ArchivedAt == null)
        {
            return ArchiveErrors.NotArchived<bool>(TreeItem.List);
        }

        var chain = await _tree.BoardAsync(list.BoardId);
        _context.Lists.Remove(list);
        await _activity.AddAsync(
            ActivityType.DeleteList,
            chain.PlaceOn(list.Id),
            actor => new DeleteListData(actor, chain.Workspace, chain.Board, ListRef.Of(list)));
        await _context.SaveChangesAsync();

        return ApiResponse<bool>.SuccessResponse(true, "List deleted successfully", 204);
    }

    public async Task<ApiResponse<ListDto>> GetByIdAsync(Guid id)
    {
        var access = await _readable.ListAsync(id, _actor.Id);
        if (_readable.ReadDenies(access, AccessTarget.List, id, _actor.Id, out ApiResponse<ListDto>? denied))
        {
            return denied;
        }

        var listDto = ListView.Of(access.Target);
        return ApiResponse<ListDto>.SuccessResponse(listDto, "List retrieved successfully", 200);
    }

    public async Task<ApiResponse<List<ListDto>>> GetAllAsync(Guid boardId, ListSearchDto searchDto)
    {
        var access = await _readable.BoardAsync(boardId, _actor.Id);
        if (_readable.ReadDenies(access, AccessTarget.Board, boardId, _actor.Id, out ApiResponse<List<ListDto>>? denied))
        {
            return denied;
        }

        var query = _readable.Lists(_actor.Id).Where(l => l.BoardId == boardId);

        if (searchDto.SearchTerm is { } term)
        {
            query = query.Where(l => l.Name.ToLower().Contains(term.ToLower()));
        }

        query = ArchiveView.Lists(query, searchDto.Archived);

        var (lists, totalCount) = await PagedQuery.ReadAsync(
            query.InSortOrder(),
            pageNumber: searchDto.PageNumber,
            pageSize: searchDto.PageSize);

        var listDtos = lists.Select(ListView.Of).ToList();

        return PagedResponse<ListDto>.SuccessResponse(
            listDtos,
            totalCount,
            pageSize: searchDto.PageSize,
            pageNumber: searchDto.PageNumber,
            message: "Lists retrieved successfully"
        );
    }

    private static List MapToEntity(CreateListWrite write, Guid actorId, double position)
    {
        return new List
        {
            Id = Guid.NewGuid(),
            Name = write.Name,
            Position = position,
            BoardId = write.BoardId,
            Color = write.Color,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = actorId
        };
    }
}
