namespace Laneway.Api;

public record CopyJobDto
(
    Guid Id,
    CopyJobKind Kind,
    Guid SourceId,
    Guid BoardId,
    Guid DestinationId,
    CopyJobStatus Status,
    Guid? ResultId,
    List<ApiError>? Errors,
    DateTime CreatedAt,
    Guid CreatedBy,
    DateTime? StartedAt,
    DateTime? FinishedAt
);
