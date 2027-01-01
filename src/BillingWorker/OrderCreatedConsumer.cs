using BillingWorker.Data;
using MassTransit;
using Shared.Contracts;

namespace BillingWorker;

public class OrderCreatedConsumer : IConsumer<OrderCreated>
{
    private readonly BillingDbContext _db;
    private readonly IPublishEndpoint _publisher;

    public OrderCreatedConsumer(BillingDbContext db, IPublishEndpoint publisher)
    {
        _db = db;
        _publisher = publisher;
    }

    public async Task Consume(ConsumeContext<OrderCreated> context)
    {
        var msg = context.Message;

        // Idempotency by OrderId
        var already = await _db.ProcessedOrders.FindAsync(msg.OrderId);
        if (already is not null)
        {
            Console.WriteLine($"[billing] Skipping duplicate OrderId={msg.OrderId}");
            return;
        }

        Console.WriteLine($"[billing] Processing OrderId={msg.OrderId} Amount={msg.Amount}");

        _db.ProcessedOrders.Add(new ProcessedOrder
        {
            OrderId = msg.OrderId,
            CustomerId = msg.CustomerId,
            Amount = msg.Amount,
            ProcessedAtUtc = DateTimeOffset.UtcNow
        });
        await _db.SaveChangesAsync();

        await _publisher.Publish(new BillingCompleted(
            OrderId: msg.OrderId,
            CustomerId: msg.CustomerId,
            Amount: msg.Amount,
            BilledAtUtc: DateTimeOffset.UtcNow,
            CorrelationId: msg.CorrelationId
        ));
    }
}
