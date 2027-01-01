using BillingWorker.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Shared.Contracts;

namespace BillingWorker;

/// <summary>
/// There is no outbox here. The broker holds the message until this method returns, so a crash on
/// any line runs it again from the top: the provider recognises the order id, the insert finds the
/// row already there, and the event goes out from the stored row.
/// </summary>
public sealed class OrderCreatedConsumer(BillingDbContext db, PaymentProvider provider) : IConsumer<OrderCreated>
{
    public async Task Consume(ConsumeContext<OrderCreated> context)
    {
        var order = context.Message;
        var cancel = context.CancellationToken;

        var charge = await db.Charges.AsNoTracking().SingleOrDefaultAsync(c => c.OrderId == order.OrderId, cancel)
            ?? await db.Keep(await provider.Charge(order, cancel), cancel);

        // Also when the row was already there: the delivery that charged may have died before this line.
        await context.Publish(charge.ToEvent(), cancel);
    }
}
