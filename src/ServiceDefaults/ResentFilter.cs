using MassTransit;
using Microsoft.Extensions.Logging;
using Shared.Contracts;

namespace ServiceDefaults;

/// <summary>
/// Tells the console that a resent message was processed. The broker only confirms that it is back
/// in the queue.
/// </summary>
sealed partial class ResentFilter<T>(IBus bus, TimeProvider clock, ILogger<ResentFilter<T>> log) : IFilter<ConsumeContext<T>> where T : class
{
    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        await next.Send(context);

        var headers = context.ReceiveContext.TransportHeaders;
        if (!Guid.TryParse(headers.Get<string>(ResendHeaders.FailureId), out var failure) || headers.Get<int>(ResendHeaders.Times) is not { } times)
            return;

        try
        {
            // On the bus, because the message fails if anything published through its own context does,
            // even when the exception was caught. The work is done: it must not go to the error queue
            // only because the console is away.
            await bus.Publish(new MessageReprocessed(failure, times, clock.GetUtcNow()), context.CancellationToken);
        }
        catch (Exception exception) when (!context.CancellationToken.IsCancellationRequested)
        {
            NotReported(failure, exception.Message);
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("resent");

    [LoggerMessage(LogLevel.Warning, "Failure {Failure} was reprocessed but the console was not told: {Reason}")]
    partial void NotReported(Guid failure, string reason);
}
