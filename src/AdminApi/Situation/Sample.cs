using AdminApi.Broker;
using AdminApi.Failures;

namespace AdminApi.Situation;

/// <summary>
/// What the console could see at one moment. Null means it could not look. An empty list for an
/// unreachable broker would make the screen say that all is well when nothing is.
/// </summary>
/// <param name="Queues">Null when the management API of the broker does not answer, even if the messages still move.</param>
public sealed record Sample(
    DateTimeOffset At,
    IReadOnlyList<QueueDepth>? Queues,
    IReadOnlyDictionary<string, ServiceHealth?> Services,
    OrderTotals? Orders,
    StoredFailures? Failures)
{
    public QueueDepth? Depth(string queue) => Queues?.FirstOrDefault(depth => depth.Name == queue);
}

/// <param name="Waiting">Set while its messages wait for something outside the service.</param>
public sealed record ServiceHealth(Wait? Waiting = null);

/// <param name="Reason">The type of the error that keeps them waiting.</param>
public sealed record Wait(DateTimeOffset Since, string Reason);

/// <summary>What order-api answers about its orders.</summary>
/// <param name="Waiting">Accepted, and billing has not said anything about them yet.</param>
/// <param name="Overdue">The oldest of those, when they have been waiting for more than a minute.</param>
/// <param name="EventsToSend">Saved with an order and still not confirmed by the broker.</param>
public sealed record OrderTotals(
    int Accepted,
    int Charged,
    int Declined,
    int Waiting,
    IReadOnlyList<Guid> Overdue,
    int EventsToSend,
    DateTimeOffset? EventsToSendSince);

/// <param name="Groups">Unsettled failures by queue and type of error.</param>
/// <param name="Explained">Overdue orders that have a failure here, so there is a reason for the delay.</param>
/// <param name="Sending">Messages that a resend still has to send.</param>
/// <param name="OrdersFailing">Orders whose charge failed and was not settled.</param>
/// <param name="OrdersDiscarded">Orders whose failed charge was discarded.</param>
public sealed record StoredFailures(
    IReadOnlyList<FailureGroup> Groups, IReadOnlySet<Guid> Explained, int Sending, int OrdersFailing, int OrdersDiscarded);
