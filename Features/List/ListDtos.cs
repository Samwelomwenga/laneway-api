using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

public record ListDto
(
    Guid Id,
    string Name,
    double Position,
    Guid BoardId,
    Color? Color,
    bool IsArchived,
    DateTime? ArchivedAt,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    Guid CreatedBy,
    Guid? UpdatedBy
);

public record BoardListDto : ListDto
{
    public BoardListDto(ListDto list, List<BoardCardDto> cards) : base(list)
    {
        Cards = cards;
    }

    [JsonPropertyOrder(1)]
    public List<BoardCardDto> Cards { get; init; }
}

public record CreateListDto
(
    string? Name,
    PositionValue? Position = null,
    Guid? Before = null,
    Guid? After = null,
    Color? Color = null
) : IPlacing
{
    public string? Name { get; init; } = Name?.Trim();
}

public record UpdateListDto
(
    string? Name,
    Color? Color = null
)
{
    public string? Name { get; init; } = Name?.Trim();
}

public record MoveListDto
(
    Guid? BoardId,
    PositionValue? Position = null,
    Guid? Before = null,
    Guid? After = null
) : IPlacing;
public record CopyListDto
(
    Guid? BoardId,
    string? Name = null,
    List<CopyPart>? Keep = null,
    PositionValue? Position = null,
    Guid? Before = null,
    Guid? After = null
) : IPlacing
{
    public string? Name { get; init; } = Name?.Trim();
}

[ModelBinder(typeof(SearchQueryBinder<ListSearchDto>))]
public record ListSearchDto
(
    int PageNumber,
    int PageSize,
    string? SearchTerm,
    ArchiveFilter Archived
) : ISearchQuery<ListSearchDto>
{
    public static ListSearchDto Read(QueryReader query) => new(
        query.PageNumber(),
        query.PageSize(),
        query.Text("searchTerm"),
        query.EnumName<ArchiveFilter>("archived") ?? ArchiveFilter.Exclude);
}
