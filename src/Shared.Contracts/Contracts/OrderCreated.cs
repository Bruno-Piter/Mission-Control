namespace Shared.Contracts;

public record OrderCreated(
    Guid OrderId,
    string CustomerId,
    decimal Amount,
    string PaymentMethod,
    DateTimeOffset OccurredAtUtc)
{
    // MassTransit finds this property by name and type and puts it on the message, so the order
    // can be seen in the broker's own page without opening the body.
    public Guid CorrelationId => OrderId;
}
