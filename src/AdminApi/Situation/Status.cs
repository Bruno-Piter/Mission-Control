using AdminApi.Data;
using AdminApi.Discarding;
using AdminApi.Failures;
using AdminApi.Resending;

namespace AdminApi.Situation;

/// <summary>Everything the main screen of the console shows. Null is "could not look".</summary>
public sealed record Status(
    DateTimeOffset At,
    IReadOnlyList<Condition> Conditions,
    IReadOnlyList<StageStatus> Stages,
    OrdersLine? Orders,
    IReadOnlyList<FailureGroup>? Groups,
    History? History)
{
    public static Status Of(Sample sample, IReadOnlyList<Condition> conditions, History? history) => new(
        sample.At,
        conditions,
        [.. Stage.All.Select(stage =>
        {
            var (service, depth) = (sample.Services[stage.Service], sample.Depth(stage.Queue));
            return new StageStatus(stage.Service, stage.Queue, service is not null, depth?.MessagesReady, depth?.MessagesUnacknowledged, service?.Waiting);
        })],
        sample.Orders is { } orders ? OrdersLine.Of(orders, sample.Failures) : null,
        sample.Failures?.Groups,
        history);
}

public sealed record StageStatus(string Service, string Queue, bool Alive, int? Ready, int? InProgress, Wait? Waiting);

/// <summary>
/// Every accepted order in exactly one place. Without the failures there is no telling which of the
/// orders with no result are failing and which are only waiting.
/// </summary>
public sealed record OrdersLine(int Accepted, int Charged, int Declined, int? Failing, int? Discarded, int? Waiting, int EventsToSend)
{
    /// <summary>
    /// Two services answer at slightly different moments, so an order can be charged in one answer
    /// and still failing in the other. It counts once, or the line would not add up.
    /// </summary>
    public static OrdersLine Of(OrderTotals orders, StoredFailures? failures)
    {
        if (failures is null)
            return new OrdersLine(orders.Accepted, orders.Charged, orders.Declined, null, null, null, orders.EventsToSend);

        var failing = Math.Min(failures.OrdersFailing, orders.Waiting);
        var discarded = Math.Min(failures.OrdersDiscarded, orders.Waiting - failing);
        return new OrdersLine(
            orders.Accepted, orders.Charged, orders.Declined, failing, discarded, orders.Waiting - failing - discarded, orders.EventsToSend);
    }
}

public sealed record History(
    IReadOnlyList<Occurrence> Occurrences, IReadOnlyList<ResendProgress> Resends, IReadOnlyList<DiscardOutcome> Discards);
