namespace Laneway.Api;

public class LedgerWrite : IOutboxRow
{
    public static TimeSpan KeepFor { get; } = TimeSpan.FromDays(90);

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public LedgerEventKind Kind { get; set; }
    public DateTime DeletionDate { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
}
