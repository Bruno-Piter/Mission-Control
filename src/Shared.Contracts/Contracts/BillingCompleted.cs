namespace Shared.Contracts;

public record BillingCompleted(
    Guid OrderId,
    string CustomerId,
    decimal Amount,
    string ProviderReference,
    DateTimeOffset BilledAtUtc)
{
    public Guid CorrelationId => OrderId;
}
