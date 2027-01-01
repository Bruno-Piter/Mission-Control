using System.Text.Json;
using AdminApi.Data;
using AdminApi.Situation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdminApi.Orders;

public static class OrderEndpoints
{
    public static void MapOrders(this WebApplication app) =>
        app.MapGet("/api/orders/{id:guid}", Find).AddEndpointFilter(Neighbours.AwayIsUnavailable);

    /// <summary>
    /// Joins what order-api knows about an order with the failures stored here. Each time comes from
    /// the clock of the service that did the work, so the sequence depends on those clocks agreeing.
    /// </summary>
    static async Task<IResult> Find(
        Guid id, Neighbours neighbours, ConsoleDbContext db, IOptions<ServiceAddresses> addresses, CancellationToken cancel)
    {
        if (await neighbours.Order(id, cancel) is not { } order)
            return Results.NotFound();

        var failures = await db.Failures.AsNoTracking()
            .Where(f => f.OrderId == id)
            .Select(f => new { Reference = new FailureReference(f.Id, f.Queue, f.ErrorType), f.Events })
            .ToListAsync(cancel);

        var story = new List<OrderEvent> { new(order.AcceptedAt, "accepted") };
        story.AddRange(order.Steps.Select(step => new OrderEvent(step.At, step.Kind, step.Detail)));
        // The end of a failure is the next step of the order, which is already there. Not when what
        // failed was the update about a step: that step has its own time, from before the failure.
        story.AddRange(
            from failure in failures
            from e in failure.Events
            where e.Kind is not FailureEventKind.Done || failure.Reference.Queue == Stage.Orders.Queue
            select new OrderEvent(e.At, JsonNamingPolicy.CamelCase.ConvertName(e.Kind.ToString()), e.Detail, failure.Reference));

        return Results.Ok(new OrderStory(
            order.Id, order.CustomerId, order.Amount, order.PaymentMethod, order.Status,
            addresses.Value.Trace(order.TraceId), [.. story.OrderBy(e => e.At)]));
    }
}

public sealed record OrderStory(
    Guid Id, string CustomerId, decimal Amount, string PaymentMethod, string Status, Uri? Trace, IReadOnlyList<OrderEvent> Events);

/// <param name="Failure">The failed message it happened to, if it was about one.</param>
public sealed record OrderEvent(DateTimeOffset At, string Kind, string? Detail = null, FailureReference? Failure = null);

public sealed record FailureReference(Guid Id, string Queue, string ErrorType);
