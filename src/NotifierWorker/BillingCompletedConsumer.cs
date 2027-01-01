using MassTransit;
using NotifierWorker.Data;
using Shared.Contracts;

namespace NotifierWorker;

/// <summary>Same order of work as billing: keep one row, then publish from the row that is there.</summary>
public sealed class BillingCompletedConsumer(NoticesDbContext db, TimeProvider clock) : IConsumer<BillingCompleted>
{
    public async Task Consume(ConsumeContext<BillingCompleted> context)
    {
        var charge = context.Message;
        var notice = await db.Keep(new Notice
        {
            OrderId = charge.OrderId,
            CustomerId = charge.CustomerId,
            Amount = charge.Amount,
            CreatedAt = clock.GetUtcNow()
        }, context.CancellationToken);

        await context.Publish(new CustomerNotified(notice.OrderId, notice.CreatedAt), context.CancellationToken);
    }
}
