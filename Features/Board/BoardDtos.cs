using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

public record BoardDto
(
    Guid Id,
    string Name,
    string Description,
    Guid WorkspaceId,
    BoardVisibility Visibility,
    bool IsArchived,
    DateTime? ArchivedAt,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    Guid CreatedBy,
    Guid? UpdatedBy
);

public record BoardViewDto : BoardDto
{
    public BoardViewDto(BoardDto board, List<LabelDto> labels, List<BoardListDto> lists, BoardViewerDto viewer) : base(board)
    {
        Labels = labels;
        Lists = lists;
        Viewer = viewer;
    }

    [JsonPropertyOrder(1)]
    public List<LabelDto> Labels { get; init; }

    [JsonPropertyOrder(1)]
    public List<BoardListDto> Lists { get; init; }

    [JsonPropertyOrder(1)]
    public BoardViewerDto Viewer { get; init; }
}

public record BoardViewerDto
(
    Role Role,
    bool IsMember,
    BoardCommenting Commenting,
    BoardAddingMembers AddingMembers
)
{
    public static BoardViewerDto Of(BoardStanding standing)
    {
        ArgumentNullException.ThrowIfNull(standing);
        return new(standing.Role, standing.IsMember, standing.Commenting, standing.AddingMembers);
    }
}

public record CreateBoardDto
(
    string? Name,
    string? Description = null,
    BoardVisibility? Visibility = null,
    BoardCommenting? Commenting = null,
    BoardAddingMembers? AddingMembers = null,
    bool? SelfJoin = null
)
{
    public string? Name { get; init; } = Name?.Trim();
}

public record UpdateBoardDto
(
    string? Name,
    string? Description = null
)
{
    public string? Name { get; init; } = Name?.Trim();
}

public record BoardSettingsDto
(
    BoardCommenting Commenting,
    BoardAddingMembers AddingMembers,
    bool SelfJoin,
    BoardVisibility Visibility
);

public record UpdateBoardSettingsDto
(
    BoardCommenting? Commenting,
    BoardAddingMembers? AddingMembers,
    bool? SelfJoin,
    BoardVisibility? Visibility
);

public record MoveBoardDto
(
    Guid? WorkspaceId
);

public record CopyBoardDto
(
    Guid? WorkspaceId,
    string? Name = null,
    List<BoardCopyPart>? Keep = null
)
{
    public string? Name { get; init; } = Name?.Trim();
}

[ModelBinder(typeof(SearchQueryBinder<BoardSearchDto>))]
public record BoardSearchDto
(
    int PageNumber,
    int PageSize,
    string? SearchTerm,
    ArchiveFilter Archived,
    BoardVisibility? Visibility
) : ISearchQuery<BoardSearchDto>
{
    public static BoardSearchDto Read(QueryReader query) => new(
        query.PageNumber(),
        query.PageSize(),
        query.Text("searchTerm"),
        query.EnumName<ArchiveFilter>("archived") ?? ArchiveFilter.Exclude,
        query.EnumName<BoardVisibility>("visibility"));
}
