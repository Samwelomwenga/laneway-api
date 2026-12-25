namespace Laneway.Api;

public interface IOutboxRow
{
    Guid Id { get; }
    int Attempts { get; }
    DateTime NextAttemptAt { get; }
}
