namespace Laneway.Api;

public class Checklist : PlacedEntity, IArchivable
{
    public required string Name { get; set; }
    public required Guid CardId { get; set; }
    public DateTime? ArchivedAt { get; set; }
    public List<CheckItem> CheckItems { get; set; } = new List<CheckItem>();
}
