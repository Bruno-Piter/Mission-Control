using MassTransit;
using Shared.Contracts;

namespace NotifierWorker;

public class BillingCompletedConsumer : IConsumer<BillingCompleted>
{
    public Task Consume(ConsumeContext<BillingCompleted> context)
    {
        var m = context.Message;
        Console.WriteLine($"[notifier] Billing completed for Order={m.OrderId} Amount={m.Amount} Corr={m.CorrelationId}");
        return Task.CompletedTask;
    }
}
