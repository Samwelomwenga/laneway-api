namespace Laneway.Api;

public class BrevoLogDelete : IOutboxRow
{
    public static TimeSpan GiveUpAfter { get; } = TimeSpan.FromDays(30);

    public Guid Id { get; set; }
    public required string Address { get; set; }
    public int Attempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
}
