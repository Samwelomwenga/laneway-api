using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

public record ChecklistDto
(
    Guid Id,
    Guid CardId,
    string Name,
    double Position,
    bool IsArchived,
    DateTime? ArchivedAt,
    List<CheckItemDto> CheckItems,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    Guid CreatedBy,
    Guid? UpdatedBy
);

public record CreateChecklistDto
(
    string? Name,
    PositionValue? Position = null,
    Guid? Before = null,
    Guid? After = null
) : IPlacing
{
    public string? Name { get; init; } = Name?.Trim();
}

public record UpdateChecklistDto
(
    string? Name
)
{
    public string? Name { get; init; } = Name?.Trim();
}

public record ReorderChecklistDto
(
    PositionValue? Position = null,
    Guid? Before = null,
    Guid? After = null
) : IPlacing;
[ModelBinder(typeof(SearchQueryBinder<ChecklistSearchDto>))]
public record ChecklistSearchDto
(
    int PageNumber,
    int PageSize,
    ArchiveFilter Archived
) : ISearchQuery<ChecklistSearchDto>
{
    public static ChecklistSearchDto Read(QueryReader query) => new(
        query.PageNumber(),
        query.PageSize(),
        query.EnumName<ArchiveFilter>("archived") ?? ArchiveFilter.Exclude);
}
