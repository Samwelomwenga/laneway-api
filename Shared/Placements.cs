using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public sealed class Placements
{
    public const double Gap = 65536;

    private readonly ApplicationDbContext _context;
    private readonly Readable _readable;

    public Placements(ApplicationDbContext context, Readable readable)
    {
        _context = context;
        _readable = readable;
    }

    public async Task<PlacementResult> ResolveInListAsync(Guid boardId, Guid listId, Placement placement, Guid userId)
    {
        await _context.LockBoardsAsync(boardId);
        await _context.LockListsAsync(listId);
        return await InListAsync(listId, placement, moving: null, userId);
    }

    public Task<PlacementResult> CheckInListAsync(Guid listId, Placement placement, Guid userId) =>
        InListAsync(listId, placement, moving: null, userId);

    public async Task<PlacementResult> ResolveMoveInListAsync(Card card, Guid listId, Placement placement, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(card);

        await _context.LockListsAsync(card.ListId, listId);
        return await InListAsync(listId, placement, card, userId);
    }

    public Task<PlacementResult> CheckOnBoardAsync(Guid boardId, Placement placement, Guid userId) =>
        OnBoardAsync(boardId, placement, moving: null, userId);

    public async Task<PlacementResult> ResolveOnBoardAsync(Guid boardId, Placement placement, Guid userId)
    {
        await _context.LockBoardsAsync(boardId);
        return await OnBoardAsync(boardId, placement, moving: null, userId);
    }

    public async Task<PlacementResult> ResolveMoveOnBoardAsync(List list, Guid boardId, Placement placement, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(list);

        await _context.LockBoardsAsync(list.BoardId, boardId);
        return await OnBoardAsync(boardId, placement, list, userId);
    }

    public async Task<PlacementResult> ResolveOnCardAsync(Guid cardId, Placement placement, Guid userId)
    {
        await _context.LockCardsAsync(cardId);
        return await OnCardAsync(cardId, placement, moving: null, userId);
    }

    public async Task<PlacementResult> ResolveReorderOnCardAsync(Checklist checklist, Placement placement, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(checklist);

        await _context.LockCardsAsync(checklist.CardId);
        return await OnCardAsync(checklist.CardId, placement, checklist, userId);
    }

    public async Task<PlacementResult> ResolveInChecklistAsync(Guid checklistId, Placement placement, Guid userId)
    {
        await _context.LockChecklistsAsync(checklistId);
        return await InChecklistAsync(checklistId, placement, moving: null, userId);
    }

    public async Task<PlacementResult> ResolveMoveInChecklistAsync(
        CheckItem checkItem, Guid checklistId, Placement placement, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(checkItem);

        await _context.LockChecklistsAsync(checkItem.ChecklistId, checklistId);
        return await InChecklistAsync(checklistId, placement, checkItem, userId);
    }

    private async Task<PlacementResult> OnBoardAsync(Guid boardId, Placement placement, List? moving, Guid userId)
    {
        var lists = await _context.Lists.Where(list => list.BoardId == boardId).InSortOrder().ToListAsync();
        var siblings = lists.ConvertAll(list => new Sibling(list, list.ArchivedAt != null));

        return await ResolveAsync(siblings, placement, moving, "List", "board",
            id => _readable.SeesAsync(_readable.Lists(userId), AccessTarget.List, id, userId));
    }

    private async Task<PlacementResult> InListAsync(Guid listId, Placement placement, Card? moving, Guid userId)
    {
        var cards = await _context.Cards.Where(card => card.ListId == listId).InSortOrder().ToListAsync();
        var siblings = cards.ConvertAll(card => new Sibling(card, card.ArchivedAt != null));

        return await ResolveAsync(siblings, placement, moving, "Card", "list",
            id => _readable.SeesAsync(_readable.Cards(userId), AccessTarget.Card, id, userId));
    }

    private async Task<PlacementResult> OnCardAsync(Guid cardId, Placement placement, Checklist? moving, Guid userId)
    {
        var checklists = await _context.Checklists
            .Where(checklist => checklist.CardId == cardId).InSortOrder().ToListAsync();
        var siblings = checklists.ConvertAll(checklist => new Sibling(checklist, checklist.ArchivedAt != null));

        return await ResolveAsync(siblings, placement, moving, "Checklist", "card",
            id => _readable.SeesAsync(_readable.Checklists(userId), AccessTarget.Checklist, id, userId));
    }

    private async Task<PlacementResult> InChecklistAsync(Guid checklistId, Placement placement, CheckItem? moving, Guid userId)
    {
        var checkItems = await _context.CheckItems
            .Where(checkItem => checkItem.ChecklistId == checklistId).InSortOrder().ToListAsync();
        var siblings = checkItems.ConvertAll(checkItem => new Sibling(checkItem, IsArchived: false));

        return await ResolveAsync(siblings, placement, moving, "Check item", "checklist",
            id => _readable.SeesAsync(_readable.CheckItems(userId), AccessTarget.CheckItem, id, userId));
    }

    private static async Task<PlacementResult> ResolveAsync(
        List<Sibling> siblings,
        Placement placement,
        PlacedEntity? moving,
        string resource,
        string container,
        Func<Guid, Task<bool>> existsAsync)
    {
        if (moving is not null)
        {
            var staying = siblings.RemoveAll(sibling => sibling.Id == moving.Id) > 0;
            if (staying && placement.IsEmpty)
            {
                return new PlacementResult(moving.Position, []);
            }
        }

        var errors = new List<ApiError>();
        var after = await AnchorAsync(placement.After, "after", siblings, resource, container, existsAsync, errors);
        var before = await AnchorAsync(placement.Before, "before", siblings, resource, container, existsAsync, errors);
        if (errors.Count > 0)
        {
            return new PlacementResult(0, errors);
        }

        if (after is not null && before is not null && !AreNeighbours(siblings, after, before))
        {
            errors.Add(new ApiError("before", ErrorCodes.NotAdjacent,
                $"'before' must name the {resource.ToLowerInvariant()} right after 'after'."));
            return new PlacementResult(0, errors);
        }

        var (position, index) = ResolvePosition(siblings, placement, after, before);
        return new PlacementResult(position ?? Respread(siblings, index), errors);
    }

    private static async Task<Sibling?> AnchorAsync(
        Guid? anchor,
        string field,
        List<Sibling> siblings,
        string resource,
        string container,
        Func<Guid, Task<bool>> existsAsync,
        List<ApiError> errors)
    {
        if (anchor is not { } id)
        {
            return null;
        }

        if (siblings.Find(sibling => sibling.Id == id) is { } sibling)
        {
            return sibling;
        }

        errors.Add(await existsAsync(id)
            ? new ApiError(field, ErrorCodes.NotSibling, $"{resource} {id} isn't in the same {container}.")
            : new ApiError(field, ErrorCodes.NotFound, $"{resource} {id} does not exist."));
        return null;
    }

    private static bool AreNeighbours(List<Sibling> siblings, Sibling after, Sibling before)
    {
        var start = siblings.IndexOf(after);
        var end = siblings.IndexOf(before);
        return start < end
               && siblings.GetRange(start + 1, end - start - 1).TrueForAll(sibling => sibling.IsArchived);
    }

    private static (double? Position, int Index) ResolvePosition(
        List<Sibling> siblings, Placement placement, Sibling? after, Sibling? before)
    {
        if (placement.Position?.Number is { } number)
        {
            return (number, siblings.Count(sibling => sibling.Position <= number));
        }

        if (after is not null)
        {
            var index = siblings.IndexOf(after) + 1;
            var next = before ?? siblings.ElementAtOrDefault(index);
            return (next is null ? Above(after.Position) : Between(after.Position, next.Position), index);
        }

        if (before is not null)
        {
            var index = siblings.IndexOf(before);
            var previous = siblings.ElementAtOrDefault(index - 1);
            return (previous is null ? Below(before.Position) : Between(previous.Position, before.Position), index);
        }

        if (placement.Position?.Edge == PositionEdge.Top)
        {
            return (siblings.Count == 0 ? Gap : Below(siblings[0].Position), 0);
        }

        return (siblings.Count == 0 ? Gap : Above(siblings[^1].Position), siblings.Count);
    }

    private static double? Between(double low, double high)
    {
        var middle = low + (high - low) / 2;
        return low < middle && middle < high ? middle : null;
    }

    private static double? Above(double largest)
    {
        var next = largest + Gap;
        return next > largest ? next : null;
    }

    private static double? Below(double smallest)
    {
        var half = smallest / 2;
        return half > 0 && half < smallest ? half : null;
    }

    private static double Respread(List<Sibling> siblings, int index)
    {
        for (var rank = 0; rank < siblings.Count; rank++)
        {
            var slot = rank < index ? rank : rank + 1;
            siblings[rank].Entity.Position = Gap * (slot + 1);
        }

        return Gap * (index + 1);
    }

    private sealed record Sibling(PlacedEntity Entity, bool IsArchived)
    {
        public Guid Id => Entity.Id;
        public double Position => Entity.Position;
    }
}
