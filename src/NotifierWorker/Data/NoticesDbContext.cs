using Microsoft.EntityFrameworkCore;
using ServiceDefaults;

namespace NotifierWorker.Data;

public class NoticesDbContext(DbContextOptions<NoticesDbContext> options) : DbContext(options)
{
    public DbSet<Notice> Notices => Set<Notice>();

    /// <summary>Keeps the first notice written for an order and returns whichever one is stored.</summary>
    public async Task<Notice> Keep(Notice notice, CancellationToken cancel)
    {
        await Database.ExecuteSqlAsync(
            $"""
            INSERT INTO notices (order_id, customer_id, amount, created_at)
            VALUES ({notice.OrderId}, {notice.CustomerId}, {notice.Amount}, {notice.CreatedAt})
            ON CONFLICT (order_id) DO NOTHING
            """, cancel);

        return await Notices.AsNoTracking().SingleAsync(n => n.OrderId == notice.OrderId, cancel);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Notice>(notice =>
        {
            notice.HasKey(n => n.OrderId);
            notice.Property(n => n.Amount).HasPrecision(18, 2);
        });
        modelBuilder.UseSnakeCase();
    }
}

/// <summary>What would have been sent to the customer. No e-mail leaves this project.</summary>
public sealed class Notice
{
    public required Guid OrderId { get; init; }
    public required string CustomerId { get; init; }
    public required decimal Amount { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
}
