using Shared.Contracts;

namespace OrderApi.Data;

public sealed class Order
{
    public required Guid Id { get; init; }
    public required string CustomerId { get; init; }
    public required decimal Amount { get; init; }
    public required string PaymentMethod { get; init; }
    public required DateTimeOffset AcceptedAt { get; init; }

    /// <summary>The trace that starts here and ends at the notice, so that a person can open it from the order.</summary>
    public string? TraceId { get; init; }

    public List<OrderStep> Steps { get; init; } = [];

    public OrderStatus Status => StatusOf(Steps.Select(step => step.Kind));

    public bool SameRequest(Order other) =>
        (CustomerId, Amount, PaymentMethod) == (other.CustomerId, other.Amount, other.PaymentMethod);

    public OrderCreated ToEvent() => new(Id, CustomerId, Amount, PaymentMethod, AcceptedAt);

    /// <summary>
    /// Depends on which facts are known and never on the order they arrived in. It is worked out
    /// on every read: a stored status would have to be right under every interleaving of events.
    /// </summary>
    public static OrderStatus StatusOf(IEnumerable<StepKind> steps)
    {
        var known = steps.ToHashSet();

        if (known.Contains(StepKind.Declined))
            return known.Count == 1 ? OrderStatus.Declined : OrderStatus.Inconsistent;
        if (known.Contains(StepKind.Notified))
            return OrderStatus.Notified;
        return known.Contains(StepKind.Charged) ? OrderStatus.Charged : OrderStatus.Accepted;
    }
}

public sealed class OrderStep
{
    public required Guid OrderId { get; init; }
    public required StepKind Kind { get; init; }
    public required DateTimeOffset At { get; init; }
    public string? Detail { get; init; }
}

public enum StepKind
{
    Charged,
    Declined,
    Notified
}

public enum OrderStatus
{
    Accepted,
    Charged,
    Declined,
    Notified,

    /// <summary>Charged and declined at once, which should never happen.</summary>
    Inconsistent
}
