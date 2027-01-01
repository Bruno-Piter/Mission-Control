using AdminApi.Broker;
using AdminApi.Failures;

namespace AdminApi.Situation;

/// <summary>
/// Works out what is wrong from one sample. It has no clock, network or database, so every rule
/// can be tested with a made-up sample.
/// </summary>
public static class Diagnosis
{
    public static IReadOnlyList<Condition> Of(Sample sample) =>
        [.. Unordered(sample).OrderBy(condition => condition.Kind)];

    static IEnumerable<Condition> Unordered(Sample sample)
    {
        if (sample.Failures is null)
            yield return new Condition(ConditionKind.DatabaseDown, "postgres");
        if (sample.Queues is null)
            yield return new Condition(ConditionKind.BrokerDown, "rabbitmq", sample.Orders?.EventsToSend ?? 0);
        if (sample.Orders is null && sample.Services[Stage.Orders.Service] is not null)
            yield return new Condition(ConditionKind.OrdersRefused, Stage.Orders.Service);

        foreach (var stage in Stage.All)
        {
            var depth = sample.Depth(stage.Queue);
            var inQueue = depth?.Total ?? 0;

            // No consumers says nothing by itself: a dead worker, one that is starting and one that
            // lost its connection all look like that from the broker.
            if (sample.Services[stage.Service] is not { } service)
                yield return new Condition(ConditionKind.ServiceDown, stage.Service, inQueue);
            else if (service.Waiting is { } wait)
                yield return new Condition(ConditionKind.Waiting, stage.Service, inQueue, wait.Since, wait.Reason);
            else if (sample.Queues is not null && depth is not { Consumers: > 0 })
                yield return new Condition(ConditionKind.Disconnected, stage.Service, inQueue);
        }

        if (sample.Queues?.Where(queue => FailedMessage.OriginOf(queue.Name) is not null).Sum(queue => queue.Total) is > 0 and var unread)
            yield return new Condition(ConditionKind.UnreadFailures, "failures", unread);

        // With the broker away they can only wait, and that is already reported above.
        if (sample is { Queues: not null, Orders: { EventsToSend: > 0 } orders })
            yield return new Condition(ConditionKind.EventsNotSent, Stage.Orders.Service, orders.EventsToSend, orders.EventsToSendSince);

        if (LostOrders(sample) is [var order, ..] lostOrders)
            yield return new Condition(ConditionKind.LostOrders, "orders", lostOrders.Count, Order: order);
        if (LostNotices(sample) is [var charged, ..] lostNotices)
            yield return new Condition(ConditionKind.LostNotices, "notices", lostNotices.Count, Order: charged);

        foreach (var queue in (sample.Failures?.Groups ?? []).Where(group => group.Open > 0).GroupBy(group => group.Queue))
            yield return new Condition(ConditionKind.Failures, queue.Key, queue.Sum(group => group.Open), queue.Min(group => group.FirstFailedAt));

        if (sample.Failures is { } failures && failures.Sending + failures.Groups.Sum(group => group.Resent) is > 0 and var onTheWay)
            yield return new Condition(ConditionKind.Resending, "resends", onTheWay);
    }

    /// <summary>
    /// True when the source that would show this kind of condition did not answer. Then its absence
    /// from the diagnosis does not mean that it is over.
    /// </summary>
    public static bool CannotTell(Sample sample, ConditionKind kind) => kind switch
    {
        ConditionKind.Failures or ConditionKind.Resending => sample.Failures is null,
        ConditionKind.Disconnected or ConditionKind.UnreadFailures => sample.Queues is null,
        ConditionKind.EventsNotSent => sample.Queues is null || sample.Orders is null,
        ConditionKind.LostOrders => LostOrders(sample) is null,
        ConditionKind.LostNotices => LostNotices(sample) is null,
        _ => false
    };

    static List<Guid>? LostOrders(Sample sample) =>
        Lost(sample, sample.Orders?.Overdue, Stage.Billing, sample.Orders?.EventsToSend > 0);

    static List<Guid>? LostNotices(Sample sample) =>
        Lost(sample, sample.Orders?.OverdueNotices, Stage.Notices, eventsToSend: false);

    /// <summary>
    /// An order that waits while every queue that could hold its message is empty will wait for
    /// ever, and nothing else reports it. Null when there is no way to know: a source is missing, or
    /// the message of the order may be one of those still on their way.
    /// </summary>
    static List<Guid>? Lost(Sample sample, IReadOnlyList<Guid>? overdue, Stage next, bool eventsToSend)
    {
        if (sample is not { Queues: { } queues, Failures: { } failures } || overdue is null)
            return null;

        List<Guid> unexplained = [.. overdue.Where(order => !failures.Explained.Contains(order))];
        var onTheWay = eventsToSend || queues.Any(queue => queue.Total > 0
            && (queue.Name == next.Queue || queue.Name == Stage.Orders.Queue || FailedMessage.OriginOf(queue.Name) is not null));
        return unexplained.Count > 0 && onTheWay ? null : unexplained;
    }
}
