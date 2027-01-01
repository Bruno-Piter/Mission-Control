using System.Diagnostics;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using OrderApi.Data;

namespace OrderApi;

public static class OrderEndpoints
{
    public static void MapOrders(this WebApplication app)
    {
        app.MapPut("/orders/{id:guid}", Accept);
        app.MapGet("/orders/{id:guid}", Find);
        app.MapGet("/orders/summary", (OrdersDbContext db, CancellationToken cancel) => db.Totals(cancel));
    }

    /// <summary>
    /// The client picks the id, so a request that timed out can simply be sent again. The same id
    /// is the key of the charge further down the line.
    /// </summary>
    static async Task<IResult> Accept(
        Guid id, OrderRequest request, OrdersDbContext db, IPublishEndpoint bus, TimeProvider clock, CancellationToken cancel)
    {
        if (request.Problems() is { Count: > 0 } problems)
            return Results.ValidationProblem(problems);

        var order = request.ToOrder(id, clock.GetUtcNow());

        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        if (await db.Insert(order, cancel))
        {
            await bus.Publish(order.ToEvent(), cancel);
            await db.SaveChangesAsync(cancel);
        }
        else if (!order.SameRequest(await db.Orders.AsNoTracking().SingleAsync(o => o.Id == id, cancel)))
        {
            return Results.Problem($"Order {id} already exists with different content.", statusCode: StatusCodes.Status409Conflict);
        }
        await transaction.CommitAsync(cancel);

        return Results.Accepted($"/orders/{id}", new { id });
    }

    static async Task<IResult> Find(Guid id, OrdersDbContext db, CancellationToken cancel)
    {
        var order = await db.Orders.AsNoTracking().Include(o => o.Steps).SingleOrDefaultAsync(o => o.Id == id, cancel);
        return order is null
            ? Results.NotFound()
            : Results.Ok(new OrderView(
                order.Id, order.CustomerId, order.Amount, order.PaymentMethod, order.Status, order.AcceptedAt, order.TraceId,
                [.. order.Steps.OrderBy(step => step.At).Select(step => new StepView(step.Kind, step.At, step.Detail))]));
    }
}

public sealed record OrderRequest(string? CustomerId, decimal Amount, string? PaymentMethod)
{
    /// <summary>The most that fits in numeric(18,2).</summary>
    const decimal Limit = 9_999_999_999_999_999.99m;

    public Dictionary<string, string[]> Problems()
    {
        var problems = new Dictionary<string, string[]>();

        if (!IsText(CustomerId))
            problems["customerId"] = ["Required, without control characters."];
        if (!IsText(PaymentMethod))
            problems["paymentMethod"] = ["Required, without control characters."];
        // The column keeps two decimals. Rounding here would charge a value nobody asked for.
        if (Amount is <= 0 or > Limit || Amount != decimal.Round(Amount, 2))
            problems["amount"] = [FormattableString.Invariant($"Must be greater than zero and up to {Limit}, with at most two decimals.")];

        return problems;
    }

    // PostgreSQL cannot store a NUL in text. The other control characters have no use here either.
    static bool IsText(string? value) => !string.IsNullOrWhiteSpace(value) && !value.Any(char.IsControl);

    public Order ToOrder(Guid id, DateTimeOffset now) => new()
    {
        Id = id,
        CustomerId = CustomerId!,
        Amount = Amount,
        PaymentMethod = PaymentMethod!,
        AcceptedAt = now,
        TraceId = Activity.Current?.TraceId.ToString()
    };
}

public sealed record OrderView(
    Guid Id,
    string CustomerId,
    decimal Amount,
    string PaymentMethod,
    OrderStatus Status,
    DateTimeOffset AcceptedAt,
    string? TraceId,
    IReadOnlyList<StepView> Steps);

public sealed record StepView(StepKind Kind, DateTimeOffset At, string? Detail);
