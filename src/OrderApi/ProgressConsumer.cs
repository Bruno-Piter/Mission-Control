using MassTransit;
using OrderApi.Data;
using Shared.Contracts;

namespace OrderApi;

/// <summary>Writes down what the other services say about an order.</summary>
public sealed class ProgressConsumer(OrdersDbContext db) : IConsumer<BillingCompleted>, IConsumer<BillingRejected>, IConsumer<CustomerNotified>
{
    public Task Consume(ConsumeContext<BillingCompleted> context) =>
        db.Record(context.Message.OrderId, StepKind.Charged, context.Message.BilledAtUtc, context.Message.ProviderReference, context.CancellationToken);

    public Task Consume(ConsumeContext<BillingRejected> context) =>
        db.Record(context.Message.OrderId, StepKind.Declined, context.Message.RejectedAtUtc, context.Message.Reason, context.CancellationToken);

    public Task Consume(ConsumeContext<CustomerNotified> context) =>
        db.Record(context.Message.OrderId, StepKind.Notified, context.Message.NotifiedAtUtc, null, context.CancellationToken);
}
