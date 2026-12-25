namespace Laneway.Api;

public sealed record DataExportStatusDto(DateTime? LastCompletedAt, int StartsLeft, DateTime? NextStartAt);
