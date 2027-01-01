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

        if (Lost(sample) is { Count: > 0 } lost)
            yield return new Condition(ConditionKind.LostOrders, lost[0].ToString(), lost.Count);

        foreach (var queue in (sample.Failures?.Groups ?? []).Where(group => group.Open > 0).GroupBy(group => group.Queue))
            yield return new Condition(ConditionKind.Failures, queue.Key, queue.Sum(group => group.Open), queue.Min(group => group.FirstFailedAt));

        if (sample.Failures is { } failures && failures.Sending + failures.Groups.Sum(group => group.Resent) is > 0 and var onTheWay)
            yield return new Condition(ConditionKind.Resending, "resends", onTheWay);
    }

    /// <summary>
    /// An order that waits while every queue that could hold its message is empty will wait for
    /// ever. It is the one failure that leaves no trace anywhere else.
    /// </summary>
    static List<Guid> Lost(Sample sample)
    {
        if (sample is not { Queues: { } queues, Orders: { EventsToSend: 0 } orders, Failures: { } failures })
            return [];

        var stillSomewhere = queues.Any(queue => queue.Total > 0
            && (queue.Name == Stage.Billing.Queue || queue.Name == Stage.Orders.Queue || FailedMessage.OriginOf(queue.Name) is not null));
        return stillSomewhere ? [] : [.. orders.Overdue.Where(order => !failures.Explained.Contains(order))];
    }
}
