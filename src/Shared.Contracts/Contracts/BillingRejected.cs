namespace Shared.Contracts;

/// <summary>The provider declined the card. Nothing goes to an error queue.</summary>
public record BillingRejected(
    Guid OrderId,
    string CustomerId,
    decimal Amount,
    string Reason,
    DateTimeOffset RejectedAtUtc)
{
    public Guid CorrelationId => OrderId;
}
