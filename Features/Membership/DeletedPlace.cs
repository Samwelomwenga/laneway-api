namespace Laneway.Api;

public class DeletedPlace
{
    public required Guid PlaceId { get; set; }
    public required ReaderPlace PlaceType { get; set; }
    public required DateTime DeletedAt { get; set; }
}
