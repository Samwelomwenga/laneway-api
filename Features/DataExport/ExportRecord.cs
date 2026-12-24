namespace Laneway.Api;

public class ExportRecord
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int FormatVersion { get; set; }
    public int? FileCount { get; set; }
}
