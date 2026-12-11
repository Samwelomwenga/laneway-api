using Microsoft.EntityFrameworkCore;

namespace Laneway.Api;

public interface ICardService
{
    Task<ApiResponse<CardDto>> CreateAsync(CreateCardWrite write);
    Task<ApiResponse<CardDto>> UpdateAsync(Guid id, UpdateCardWrite write);
    Task<ApiResponse<CardDto>> MoveAsync(Guid id, MoveCardWrite write);
    Task<ApiResponse<CardViewDto>> GetByIdAsync(Guid id);
    Task<ApiResponse<List<CardDto>>> GetAllAsync(Guid listId, CardSearchDto searchDto);
    Task<ApiResponse<List<CardDto>>> GetArchivedOnBoardAsync(Guid boardId, BoardCardSearchDto searchDto);
    Task<ApiResponse<bool>> AddLabelAsync(Guid cardId, Guid labelId);
    Task<ApiResponse<bool>> RemoveLabelAsync(Guid cardId, Guid labelId);
    Task<ApiResponse<bool>> SetCoverAsync(Guid id, CoverDto coverDto);
    Task<ApiResponse<bool>> SetArchivedAsync(Guid id, ArchivedWrite archived);
    Task<ApiResponse<bool>> DeleteAsync(Guid id);
}
public class CardService : ICardService
{
    private const int MoveAttempts = 3;

    private readonly ApplicationDbContext _context;
    private readonly Actor _actor;
    private readonly Placements _placements;
    private readonly ArchiveGuard _archive;
    private readonly LabelMatching _labelMatching;
    private readonly BoardCaps _caps;
    private readonly CardCompletion _completion;
    private readonly CardReads _reads;
    private readonly ActivityWriter _activity;
    private readonly ActivityTree _tree;
    private readonly Readable _readable;

    public CardService(
        ApplicationDbContext context,
        Actor actor,
        Placements placements,
        ArchiveGuard archive,
        LabelMatching labelMatching,
        BoardCaps caps,
        CardCompletion completion,
        CardReads reads,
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
        _completion = completion;
        _reads = reads;
        _activity = activity;
        _tree = tree;
        _readable = readable;
    }

    public async Task<ApiResponse<CardDto>> CreateAsync(CreateCardWrite write)
    {
        var listId = write.ListId;
        await using var transaction = await _context.Database.BeginTransactionAsync();

        var access = await _readable.ListAsync(listId, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.List, listId, _actor.Id, out ApiResponse<CardDto>? denied))
        {
            return denied;
        }

        var boardId = access.Target.BoardId;

        var (labels, errors) = await ResolveLabelsAsync(boardId, write.LabelIds);
        var placed = await _placements.ResolveInListAsync(boardId, listId, Placement.Of(write), _actor.Id);
        errors.AddRange(placed.Errors);

        if (errors.Count > 0)
        {
            return ReferenceErrors.Invalid<CardDto>(errors);
        }

        if (await _archive.OnListAsync(listId) is { } archived)
        {
            return ArchiveErrors.NoCreate<CardDto>(archived, null, TreeItem.Card);
        }

        if (await _caps.ExceededAsync(boardId, new BoardGrowth(Cards: 1)) is { } full)
        {
            return BoardCaps.Full<CardDto>(full);
        }

        var card = MapToEntity(write, _actor.Id, placed.Position);
        card.Labels.AddRange(labels);

        _context.Cards.Add(card);
        var chain = await _tree.ListAsync(listId);
        await _activity.AddAsync(
            ActivityType.CreateCard,
            chain.PlaceOn(card.Id),
            actor => new CreateCardData(
                actor,
                chain.Workspace,
                chain.Board,
                chain.List,
                CardRef.Of(card),
                labels.Count > 0 ? LabelRefs(labels) : null));
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        var cardDto = CardView.Of(card, default, attachmentCount: 0, commentCount: 0);

        return ApiResponse<CardDto>.SuccessResponse(cardDto, "Card created successfully", 201);
    }

    public async Task<ApiResponse<CardDto>> UpdateAsync(Guid id, UpdateCardWrite write)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();

        var access = await _readable.CardAsync(id, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.Card, id, _actor.Id, out ApiResponse<CardDto>? denied))
        {
            return denied;
        }

        var card = await LockedWithLabelsAsync(access.Target);

        var (labels, referenceErrors) = await ResolveLabelsAsync(
            await _context.BoardOfListAsync(card.ListId), write.LabelIds);
        if (referenceErrors.Count > 0)
        {
            return ReferenceErrors.Invalid<CardDto>(referenceErrors);
        }

        if (await _archive.OnCardAsync(id) is { } archived)
        {
            return ArchiveErrors.ReadOnly<CardDto>(archived, TreeItem.Card);
        }

        var watch = TouchesCompletion(card, write) ? await _completion.WatchAsync(id) : null;

        card.Apply(write);

        var labelsChanged = !card.Labels.Select(label => label.Id).ToHashSet().SetEquals(labels.Select(label => label.Id));
        var oldLabels = labelsChanged ? LabelRefs(card.Labels) : null;
        card.Labels.Clear();
        card.Labels.AddRange(labels);
        _context.StampChange(card, _actor, relatedChanged: labelsChanged);

        var tracked = _context.Entry(card);
        if (tracked.Changed())
        {
            var old = CardFields.Changed(tracked, oldLabels);
            var chain = await _tree.ListAsync(card.ListId);
            await _activity.AddAsync(
                ActivityType.UpdateCard,
                chain.PlaceOn(card.Id),
                actor => new UpdateCardData(
                    actor,
                    chain.Workspace,
                    chain.Board,
                    chain.List,
                    CardRef.Of(card),
                    labelsChanged ? LabelRefs(labels) : null,
                    old,
                    watch?.Change()));
        }

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        var cardDto = await _reads.OfAsync(card);

        return ApiResponse<CardDto>.SuccessResponse(cardDto, "Card updated successfully");
    }

    public async Task<ApiResponse<CardDto>> MoveAsync(Guid id, MoveCardWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);

        var listId = write.ListId;
        var placement = Placement.Of(write);

        for (var attempt = 1; attempt <= MoveAttempts; attempt++)
        {
            if (await MoveOnceAsync(id, listId, placement) is { } response)
            {
                return response;
            }

            _context.ChangeTracker.Clear();
        }

        throw new InvalidOperationException(
            $"Card {id} could not move to list {listId}. The list kept changing board.");
    }

    private async Task<ApiResponse<CardDto>?> MoveOnceAsync(Guid id, Guid listId, Placement placement)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();

        var access = await _readable.CardAsync(id, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.Card, id, _actor.Id, out ApiResponse<CardDto>? denied))
        {
            return denied;
        }

        var target = await _readable.ListAsync(listId, _actor.Id);
        if (_readable.TargetDenies(target, BoardAction.Edit, "listId", AccessTarget.List, listId, _actor.Id, out denied))
        {
            return denied;
        }

        var card = access.Target;
        await _context.Entry(card).Collection(c => c.Labels).LoadAsync();
        var sourceBoardId = await _context.BoardOfListAsync(card.ListId);
        var boardId = target.Target.BoardId;

        var crossesBoards = boardId != sourceBoardId;
        if (crossesBoards)
        {
            await _context.TryLockBoardAsync(boardId);
        }

        var placed = await _placements.ResolveMoveInListAsync(card, listId, placement, _actor.Id);

        var listChangedBoard = await _context.BoardOfListAsync(listId) != boardId;
        if (listChangedBoard)
        {
            return null;
        }

        if (placed.Errors.Count > 0)
        {
            return ReferenceErrors.Invalid<CardDto>(placed.Errors);
        }

        if (await _archive.OnCardAsync(id) is { } readOnly)
        {
            return ArchiveErrors.ReadOnly<CardDto>(readOnly, TreeItem.Card);
        }

        if (await _archive.OnListAsync(listId) is { } archived)
        {
            return ArchiveErrors.NoCreate<CardDto>(archived, "listId", TreeItem.Card);
        }

        var swaps = new List<LabelSwap>();
        if (crossesBoards)
        {
            var growth = new BoardGrowth(
                Cards: 1, Labels: await _labelMatching.CountCreatedAsync(card.Labels, boardId));
            if (await _caps.ExceededAsync(boardId, growth) is { } full)
            {
                return BoardCaps.Full<CardDto>(full);
            }

            var matches = await _labelMatching.CarryToBoardAsync([card], boardId);
            swaps.AddRange(matches.ConvertAll(match =>
                new LabelSwap(LabelRef.Of(match.From), LabelRef.Of(match.To), match.Created)));
        }

        var leaving = card.ListId;
        var wasAt = card.Position;
        card.ListId = listId;
        card.Position = placed.Position;
        _context.StampChange(card, _actor);

        if (_context.Entry(card).Changed())
        {
            var to = await _tree.ListAsync(listId);
            var origin = leaving == listId
                ? null
                : CardOrigin.Between(await _tree.ListAsync(leaving), to);
            await _activity.AddAsync(
                ActivityType.MoveCard,
                new ActivityPlace(
                    WorkspaceId: to.Workspace.Id,
                    BoardId: to.Board.Id,
                    ListId: to.List.Id,
                    CardId: card.Id,
                    FromWorkspaceId: origin?.Workspace?.Id,
                    FromBoardId: origin?.Board?.Id,
                    FromListId: origin?.List.Id),
                actor => new MoveCardData(
                    actor,
                    to.Workspace,
                    to.Board,
                    to.List,
                    CardRef.Of(card),
                    new PositionChange(wasAt, card.Position),
                    origin,
                    swaps.Count > 0 ? swaps : null));
        }

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        return ApiResponse<CardDto>.SuccessResponse(
            await _reads.OfAsync(card),
            "Card moved successfully");
    }

    public async Task<ApiResponse<CardViewDto>> GetByIdAsync(Guid id)
    {
        var access = await _readable.CardAsync(id, _actor.Id);
        if (_readable.ReadDenies(access, AccessTarget.Card, id, _actor.Id, out ApiResponse<CardViewDto>? denied))
        {
            return denied;
        }

        var card = access.Target;
        await _context.Entry(card).Collection(c => c.Labels).LoadAsync();

        var checklists = await ArchiveView.Checklists(
                _context.Checklists.Where(c => c.CardId == id), ArchiveFilter.Include)
            .InSortOrder()
            .Include(c => c.CheckItems)
            .ToListAsync();
        var attachments = await _context.Attachments
            .Where(attachment => attachment.CardId == id)
            .NewestFirst()
            .ToListAsync();

        var cardView = new CardViewDto(
            await _reads.OfAsync(card),
            checklists.ConvertAll(ChecklistView.Of),
            attachments.ConvertAll(AttachmentView.Of));

        return ApiResponse<CardViewDto>.SuccessResponse(cardView, "Card retrieved successfully");
    }
    public async Task<ApiResponse<List<CardDto>>> GetAllAsync(Guid listId, CardSearchDto searchDto)
    {
        var access = await _readable.ListAsync(listId, _actor.Id);
        if (_readable.ReadDenies(access, AccessTarget.List, listId, _actor.Id, out ApiResponse<List<CardDto>>? denied))
        {
            return denied;
        }

        var query = _readable.Cards(_actor.Id).Where(c => c.ListId == listId);

        if (searchDto.SearchTerm is { } term)
        {
            query = query.Where(c => c.Title.ToLower().Contains(term.ToLower()) ||
                                     c.Description.ToLower().Contains(term.ToLower()));
        }

        query = ArchiveView.Cards(query, searchDto.Archived);

        if (searchDto.DueDate is { } dueDate)
        {
            var dayStart = DateTime.SpecifyKind(dueDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
            var dayEnd = dayStart.AddDays(1);
            query = query.Where(c => c.DueDate >= dayStart && c.DueDate < dayEnd);
        }

        if (searchDto.DueBefore is { } dueBefore)
        {
            var before = dueBefore.UtcDateTime;
            query = query.Where(c => c.DueDate < before);
        }

        if (searchDto.StartFrom is { } startFrom)
        {
            var from = startFrom.UtcDateTime;
            query = query.Where(c => c.StartDate >= from);
        }

        if (searchDto.IsDueComplete is { } isDueComplete)
        {
            query = query.Where(_completion.Matching(isDueComplete));
        }

        var (cards, totalCount) = await PagedQuery.ReadAsync(
            query.InSortOrder().Include(c => c.Labels),
            pageNumber: searchDto.PageNumber,
            pageSize: searchDto.PageSize);

        return PagedResponse<CardDto>.SuccessResponse(
            await _reads.OfAsync(cards),
            totalCount,
            pageSize: searchDto.PageSize,
            pageNumber: searchDto.PageNumber,
            message: "Cards retrieved successfully"
        );
    }
    public async Task<ApiResponse<List<CardDto>>> GetArchivedOnBoardAsync(Guid boardId, BoardCardSearchDto searchDto)
    {
        ArgumentNullException.ThrowIfNull(searchDto);

        var access = await _readable.BoardAsync(boardId, _actor.Id);
        if (_readable.ReadDenies(access, AccessTarget.Board, boardId, _actor.Id, out ApiResponse<List<CardDto>>? denied))
        {
            return denied;
        }

        var query = _readable.Cards(_actor.Id).Where(c => c.ArchivedAt != null
            && _context.Lists.Any(list => list.Id == c.ListId && list.BoardId == boardId && list.ArchivedAt == null));

        if (searchDto.SearchTerm is { } term)
        {
            query = query.Where(c => c.Title.ToLower().Contains(term.ToLower()) ||
                                     c.Description.ToLower().Contains(term.ToLower()));
        }

        var (cards, totalCount) = await PagedQuery.ReadAsync(
            query.OrderByDescending(c => c.ArchivedAt).ThenByDescending(c => c.Id).Include(c => c.Labels),
            pageNumber: searchDto.PageNumber,
            pageSize: searchDto.PageSize);

        return PagedResponse<CardDto>.SuccessResponse(
            await _reads.OfAsync(cards),
            totalCount,
            pageSize: searchDto.PageSize,
            pageNumber: searchDto.PageNumber,
            message: "Cards retrieved successfully"
        );
    }

    public Task<ApiResponse<bool>> AddLabelAsync(Guid cardId, Guid labelId) =>
        ChangeLabelAsync(cardId, labelId, add: true);

    public Task<ApiResponse<bool>> RemoveLabelAsync(Guid cardId, Guid labelId) =>
        ChangeLabelAsync(cardId, labelId, add: false);

    private async Task<ApiResponse<bool>> ChangeLabelAsync(Guid cardId, Guid labelId, bool add)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync();

        var access = await _readable.CardAsync(cardId, _actor.Id);
        if (_readable.ReadDenies(access, AccessTarget.Card, cardId, _actor.Id, out ApiResponse<bool>? denied))
        {
            return denied;
        }

        var label = await _readable.Labels(_actor.Id).FirstOrDefaultAsync(l => l.Id == labelId);
        if (label == null)
        {
            return _readable.NotFound<bool>(AccessTarget.Label, labelId, _actor.Id);
        }

        if (BoardRules.Refusal(access.Standing, BoardAction.Edit) is { } refusal)
        {
            return _readable.Refused<bool>(refusal, AccessTarget.Card, cardId, _actor.Id);
        }

        var card = await LockedWithLabelsAsync(access.Target);

        var boardId = await _context.BoardOfListAsync(card.ListId);
        if (boardId is { } board && label.BoardId != board)
        {
            return ReferenceErrors.Invalid<bool>([NotOnBoard("labelId", labelId, board)]);
        }

        if (await _archive.OnCardAsync(cardId) is { } archived)
        {
            return ArchiveErrors.ReadOnly<bool>(archived, TreeItem.Card);
        }

        var message = add ? "Label added to the card" : "Label removed from the card";
        var onCard = card.Labels.Find(l => l.Id == labelId);
        var changesTheSet = add ? onCard is null : onCard is not null;
        if (!changesTheSet)
        {
            return ApiResponse<bool>.SuccessResponse(true, message, 204);
        }

        if (add && card.Labels.Count >= FieldLimits.LabelsPerCard)
        {
            return ApiResponse<bool>.ErrorResponse("The card is full", 409,
            [
                new ApiError(null, ErrorCodes.LimitReached,
                    $"A card holds at most {FieldLimits.LabelsPerCard} labels. This one has {card.Labels.Count}.")
            ]);
        }

        if (add)
        {
            card.Labels.Add(label);
        }
        else
        {
            card.Labels.Remove(onCard!);
        }

        _context.StampChange(card, _actor, relatedChanged: true);
        var chain = await _tree.ListAsync(card.ListId);
        await _activity.AddAsync(
            add ? ActivityType.AddLabelToCard : ActivityType.RemoveLabelFromCard,
            chain.PlaceOn(card.Id),
            actor => new CardLabelData(
                actor,
                chain.Workspace,
                chain.Board,
                chain.List,
                CardRef.Of(card),
                LabelRef.Of(label)));
        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        return ApiResponse<bool>.SuccessResponse(true, message, 204);
    }

    public async Task<ApiResponse<bool>> SetCoverAsync(Guid id, CoverDto coverDto)
    {
        ArgumentNullException.ThrowIfNull(coverDto);

        var access = await _readable.CardAsync(id, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.Card, id, _actor.Id, out ApiResponse<bool>? denied))
        {
            return denied;
        }

        var card = access.Target;

        if (coverDto.AttachmentId is { } attachmentId && await CoverErrorAsync(id, attachmentId) is { } error)
        {
            return ReferenceErrors.Invalid<bool>([error]);
        }

        if (await _archive.OnCardAsync(id) is { } archived)
        {
            return ArchiveErrors.ReadOnly<bool>(archived, TreeItem.Card);
        }

        var wasAttachmentId = card.CoverAttachmentId;
        var wasColor = card.CoverColor;
        card.CoverAttachmentId = coverDto.AttachmentId;
        card.CoverColor = coverDto.Color;
        _context.StampChange(card, _actor);

        if (_context.Entry(card).Changed())
        {
            var cover = CoverRef.Of(await CoverRefAsync(card.CoverAttachmentId), card.CoverColor);
            var was = CoverRef.Of(await CoverRefAsync(wasAttachmentId), wasColor);
            var chain = await _tree.ListAsync(card.ListId);
            await _activity.AddAsync(
                ActivityType.UpdateCardCover,
                chain.PlaceOn(card.Id),
                actor => new UpdateCardCoverData(
                    actor,
                    chain.Workspace,
                    chain.Board,
                    chain.List,
                    CardRef.Of(card),
                    cover,
                    was));
        }

        await _context.SaveChangesAsync();

        return ApiResponse<bool>.SuccessResponse(
            true, coverDto is { AttachmentId: null, Color: null } ? "Cover cleared" : "Cover set", 204);
    }

    private async Task<AttachmentRef?> CoverRefAsync(Guid? attachmentId) =>
        attachmentId is { } coveredBy ? await _tree.AttachmentRefAsync(coveredBy) : null;

    private async Task<ApiError?> CoverErrorAsync(Guid cardId, Guid attachmentId)
    {
        var attachment = await _readable.Attachments(_actor.Id)
            .Where(a => a.Id == attachmentId)
            .Select(a => new { a.CardId, a.MimeType })
            .FirstOrDefaultAsync();

        if (attachment is null)
        {
            _readable.HiddenField(AccessTarget.Attachment, attachmentId, _actor.Id);
            return new ApiError("attachmentId", ErrorCodes.NotFound, $"Attachment {attachmentId} does not exist.");
        }

        if (attachment.CardId != cardId)
        {
            return new ApiError("attachmentId", ErrorCodes.NotOnCard,
                $"Attachment {attachmentId} isn't on card {cardId}.");
        }

        return AttachmentFileTypes.IsImage(attachment.MimeType)
            ? null
            : new ApiError("attachmentId", ErrorCodes.NotImage,
                $"A cover has to be a file of one of these types: {AttachmentFileTypes.ImageExtensions}.");
    }

    public async Task<ApiResponse<bool>> SetArchivedAsync(Guid id, ArchivedWrite archived)
    {
        var access = await _readable.CardAsync(id, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.Card, id, _actor.Id, out ApiResponse<bool>? denied))
        {
            return denied;
        }

        var card = access.Target;

        if (await _archive.OnListAsync(card.ListId) is { } holder)
        {
            return ArchiveErrors.RestoreFirst<bool>(holder, TreeItem.Card);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();

        if (card.ArchivedAt != null && !archived.Value
            && await _context.BoardOfListAsync(card.ListId) is { } boardId
            && await _caps.ExceededAsync(boardId, new BoardGrowth(Cards: 1)) is { } full)
        {
            return BoardCaps.Full<bool>(full);
        }

        var response = await _context.SetArchivedAsync(card, _actor, archived, "Card", async archiving =>
        {
            var chain = await _tree.ListAsync(card.ListId);
            await _activity.AddAsync(
                archiving ? ActivityType.ArchiveCard : ActivityType.RestoreCard,
                chain.PlaceOn(card.Id),
                actor => new ArchiveCardData(
                    actor, chain.Workspace, chain.Board, chain.List, CardRef.Of(card)));
        });
        await transaction.CommitAsync();

        return response;
    }

    public async Task<ApiResponse<bool>> DeleteAsync(Guid id)
    {
        var access = await _readable.CardAsync(id, _actor.Id);
        if (_readable.Denies(access, BoardAction.Edit, AccessTarget.Card, id, _actor.Id, out ApiResponse<bool>? denied))
        {
            return denied;
        }

        var card = access.Target;

        if (await _archive.OnListAsync(card.ListId) is { } archived)
        {
            return ArchiveErrors.ReadOnly<bool>(archived, TreeItem.Card);
        }

        if (card.ArchivedAt == null)
        {
            return ArchiveErrors.NotArchived<bool>(TreeItem.Card);
        }

        var chain = await _tree.ListAsync(card.ListId);
        _context.Cards.Remove(card);
        await _activity.AddAsync(
            ActivityType.DeleteCard,
            chain.PlaceOn(card.Id),
            actor => new DeleteCardData(actor, chain.Workspace, chain.Board, chain.List, CardRef.Of(card)));
        await _context.SaveChangesAsync();

        return ApiResponse<bool>.SuccessResponse(true, "Card deleted successfully", 204);
    }

    private async Task<Card> LockedWithLabelsAsync(Card card)
    {
        await _context.TryLockCardAsync(card.Id);
        await _context.Entry(card).ReloadAsync();
        await _context.Entry(card).Collection(c => c.Labels).LoadAsync();
        return card;
    }

    private static bool TouchesCompletion(Card card, UpdateCardWrite write) =>
        card.DueDate != write.DueDate || card.IsDueComplete != write.IsDueComplete;

    private static IReadOnlyList<LabelRef> LabelRefs(List<Label> labels) => labels.ConvertAll(LabelRef.Of);

    private async Task<(List<Label> Labels, List<ApiError> Errors)> ResolveLabelsAsync(
        Guid? boardId, List<Guid>? labelIds)
    {
        var errors = new List<ApiError>();

        var ids = labelIds ?? [];
        var labels = await _readable.Labels(_actor.Id).Where(l => ids.Contains(l.Id)).ToListAsync();
        var seen = new HashSet<Guid>();
        for (var index = 0; index < ids.Count; index++)
        {
            var id = ids[index];
            if (!seen.Add(id))
            {
                continue;
            }

            var field = $"labelIds[{index}]";
            var label = labels.Find(l => l.Id == id);
            if (label is null)
            {
                _readable.HiddenField(AccessTarget.Label, id, _actor.Id);
                errors.Add(new ApiError(field, ErrorCodes.NotFound, $"Label {id} does not exist."));
            }
            else if (boardId is { } board && label.BoardId != board)
            {
                errors.Add(NotOnBoard(field, id, board));
            }
        }

        return (labels, errors);
    }

    private static ApiError NotOnBoard(string field, Guid labelId, Guid boardId) =>
        new(field, ErrorCodes.NotOnBoard, $"Label {labelId} isn't on board {boardId}.");
    private static Card MapToEntity(CreateCardWrite write, Guid actorId, double position)
    {
        return new Card
        {
            Id = Guid.NewGuid(),
            Title = write.Title,
            Description = write.Description,
            DueDate = write.DueDate,
            Position = position,
            ListId = write.ListId,
            IsDueComplete = write.IsDueComplete,
            StartDate = write.StartDate,
            DueReminderMinutes = write.DueReminderMinutes,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = actorId
        };
    }
}
