namespace Shared.Contracts;

public record CustomerNotified(Guid OrderId, DateTimeOffset NotifiedAtUtc)
{
    public Guid CorrelationId => OrderId;
}
