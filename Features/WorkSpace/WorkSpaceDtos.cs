using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[JsonDerivedType(typeof(WorkSpaceDto))]
public record WorkspaceSummaryDto
(
    Guid Id,
    string Name
);

public record WorkSpaceDto
(
    Guid Id,
    string Name,
    string Description,
    WorkspaceVisibility Visibility,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    Guid CreatedBy,
    Guid? UpdatedBy
) : WorkspaceSummaryDto(Id, Name);
public record CreateWorkSpaceDto
(
    string? Name,
    WorkspaceVisibility? Visibility,
    string? Description = null
)
{
    public string? Name { get; init; } = Name?.Trim();
}
public record UpdateWorkSpaceDto
(
    string? Name,
    WorkspaceVisibility? Visibility,
    string? Description = null
)
{
    public string? Name { get; init; } = Name?.Trim();
}
[ModelBinder(typeof(SearchQueryBinder<WorkSpaceSearchDto>))]
public record WorkSpaceSearchDto
(
    int PageNumber,
    int PageSize,
    string? SearchTerm,
    WorkspaceVisibility? Visibility,
    string? Sort = null
) : ISearchQuery<WorkSpaceSearchDto>
{
    private const string OldestFirstSort = "createdAt";
    private const string NewestFirstSort = "-createdAt";

    public bool IsNewestFirst() => Sort == NewestFirstSort;

    public static WorkSpaceSearchDto Read(QueryReader query) => new(
        query.PageNumber(),
        query.PageSize(),
        query.Text("searchTerm"),
        query.EnumName<WorkspaceVisibility>("visibility"),
        query.OneOf("sort", OldestFirstSort, NewestFirstSort));
}
