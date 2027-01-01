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
        var order = context.Message;

        var charge = await _db.ProcessedOrders.FindAsync(order.OrderId) ?? await Charge(order);

        // Published from the stored row, and also when the row was already there:
        // finding it means a previous delivery charged, not that it got as far as this line.
        await _publisher.Publish(new BillingCompleted(
            OrderId: charge.OrderId,
            CustomerId: charge.CustomerId,
            Amount: charge.Amount,
            BilledAtUtc: charge.ProcessedAtUtc,
            CorrelationId: order.CorrelationId
        ));
    }

    async Task<ProcessedOrder> Charge(OrderCreated order)
    {
        var charge = new ProcessedOrder
        {
            OrderId = order.OrderId,
            CustomerId = order.CustomerId,
            Amount = order.Amount,
            ProcessedAtUtc = DateTimeOffset.UtcNow
        };
        _db.ProcessedOrders.Add(charge);
        await _db.SaveChangesAsync();
        return charge;
    }
}
