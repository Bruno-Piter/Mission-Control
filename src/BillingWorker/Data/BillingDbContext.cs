using Microsoft.EntityFrameworkCore;
using ServiceDefaults;
using Shared.Contracts;

namespace BillingWorker.Data;

public class BillingDbContext(DbContextOptions<BillingDbContext> options) : DbContext(options)
{
    public DbSet<Charge> Charges => Set<Charge>();

    /// <summary>
    /// Keeps the first charge recorded for an order and returns whichever one is stored. Two
    /// copies of a message arriving together both get here; neither of them fails.
    /// </summary>
    public async Task<Charge> Keep(Charge charge, CancellationToken cancel)
    {
        await Database.ExecuteSqlAsync(
            $"""
            INSERT INTO charges (order_id, customer_id, amount, provider_reference, decline_reason, decided_at)
            VALUES ({charge.OrderId}, {charge.CustomerId}, {charge.Amount}, {charge.ProviderReference}, {charge.DeclineReason}, {charge.DecidedAt})
            ON CONFLICT (order_id) DO NOTHING
            """, cancel);

        return await Charges.AsNoTracking().SingleAsync(c => c.OrderId == charge.OrderId, cancel);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Charge>(charge =>
        {
            charge.HasKey(c => c.OrderId);
            charge.Property(c => c.Amount).HasPrecision(18, 2);
        });
        modelBuilder.UseSnakeCase();
    }
}

/// <summary>What the provider decided about an order. One order, one decision: a refusal is final.</summary>
public sealed class Charge
{
    public required Guid OrderId { get; init; }
    public required string CustomerId { get; init; }
    public required decimal Amount { get; init; }
    public string? ProviderReference { get; init; }
    public string? DeclineReason { get; init; }
    public required DateTimeOffset DecidedAt { get; init; }

    public object ToEvent() => ProviderReference is null
        ? new BillingRejected(OrderId, CustomerId, Amount, DeclineReason ?? "unknown", DecidedAt)
        : new BillingCompleted(OrderId, CustomerId, Amount, ProviderReference, DecidedAt);
}
