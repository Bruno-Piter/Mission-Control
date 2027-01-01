using MassTransit;
using Microsoft.EntityFrameworkCore;
using ServiceDefaults;

namespace OrderApi.Data;

public class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderStep> OrderSteps => Set<OrderStep>();

    /// <summary>
    /// False when the id is already taken. A request racing for the same id waits here until the
    /// other one commits, and then finds out.
    /// </summary>
    public async Task<bool> Insert(Order order, CancellationToken cancel) =>
        await Database.ExecuteSqlAsync(
            $"""
            INSERT INTO orders (id, customer_id, amount, payment_method, accepted_at, trace_id)
            VALUES ({order.Id}, {order.CustomerId}, {order.Amount}, {order.PaymentMethod}, {order.AcceptedAt}, {order.TraceId})
            ON CONFLICT (id) DO NOTHING
            """, cancel) == 1;

    /// <summary>One row per fact: an event that comes twice changes nothing, and the order they come in does not matter.</summary>
    public Task Record(Guid orderId, StepKind kind, DateTimeOffset at, string? detail, CancellationToken cancel) =>
        Database.ExecuteSqlAsync(
            $"""
            INSERT INTO order_steps (order_id, kind, at, detail)
            VALUES ({orderId}, {kind.ToString()}, {at}, {detail})
            ON CONFLICT (order_id, kind) DO NOTHING
            """, cancel);

    /// <summary>
    /// Reads the whole table every time it is called. Good for a demo; with real volume this
    /// would be a row of counters kept in the same transactions that write the steps.
    /// </summary>
    public Task<OrderTotals> Totals(CancellationToken cancel) =>
        Database.SqlQuery<OrderTotals>(
            $"""
            WITH outcome AS (
                SELECT o.id, o.accepted_at,
                       max(s.at) FILTER (WHERE s.kind = 'Charged') AS charged_at,
                       coalesce(bool_or(s.kind = 'Declined'), false) AS declined,
                       coalesce(bool_or(s.kind = 'Notified'), false) AS notified
                FROM orders o LEFT JOIN order_steps s ON s.order_id = o.id
                GROUP BY o.id
            )
            SELECT count(*)::int AS "Accepted",
                   count(charged_at)::int AS "Charged",
                   count(*) FILTER (WHERE declined AND charged_at IS NULL)::int AS "Declined",
                   count(*) FILTER (WHERE NOT declined AND charged_at IS NULL)::int AS "Waiting",
                   ARRAY(SELECT id FROM outcome
                         WHERE NOT declined AND charged_at IS NULL AND accepted_at < now() - interval '1 minute'
                         ORDER BY accepted_at) AS "Overdue",
                   ARRAY(SELECT id FROM outcome
                         WHERE NOT notified AND charged_at < now() - interval '1 minute'
                         ORDER BY charged_at) AS "OverdueNotices",
                   (SELECT count(*) FROM "OutboxMessage")::int AS "EventsToSend",
                   (SELECT min("SentTime") FROM "OutboxMessage") AS "EventsToSendSince"
            FROM outcome
            """).SingleAsync(cancel);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(order =>
        {
            order.HasKey(o => o.Id);
            order.Property(o => o.Id).ValueGeneratedNever();
            order.Property(o => o.Amount).HasPrecision(18, 2);
            order.HasMany(o => o.Steps).WithOne().HasForeignKey(s => s.OrderId);
        });
        modelBuilder.Entity<OrderStep>(step =>
        {
            step.HasKey(s => new { s.OrderId, s.Kind });
            step.Property(s => s.Kind).HasConversion<string>();
        });
        modelBuilder.UseSnakeCase();
        modelBuilder.AddTransactionalOutboxEntities();
    }
}

/// <param name="Waiting">Accepted, and billing has not said anything about it yet.</param>
/// <param name="Overdue">Those that have been waiting for more than a minute, the oldest first.</param>
/// <param name="OverdueNotices">Charged for more than a minute, and the customer was not told.</param>
/// <param name="EventsToSend">Saved with an order and still not confirmed by the broker.</param>
public sealed record OrderTotals(
    int Accepted,
    int Charged,
    int Declined,
    int Waiting,
    Guid[] Overdue,
    Guid[] OverdueNotices,
    int EventsToSend,
    DateTimeOffset? EventsToSendSince);
