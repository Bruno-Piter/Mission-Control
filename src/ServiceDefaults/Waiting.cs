using System.Collections.Concurrent;
using MassTransit;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ServiceDefaults;

/// <summary>
/// Which messages wait for something outside this service, since when and for what. The broker
/// cannot tell: a slow consumer and one stuck behind an outage both just hold messages without an ack.
/// </summary>
public sealed class WaitingStatus(TimeProvider clock) : IHealthCheck
{
    readonly ConcurrentDictionary<ReceiveContext, Wait> _messages = new();

    internal void Waits(ReceiveContext message, TransientException reason) =>
        _messages.AddOrUpdate(message, _ => new Wait(clock.GetUtcNow(), reason), (_, wait) => wait with { Reason = reason });

    internal void Leaves(ReceiveContext message) => _messages.TryRemove(message, out _);

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(_messages.Values.MinBy(wait => wait.Since) is not { } oldest
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded(oldest.Reason.Message, data: new Dictionary<string, object>
            {
                ["since"] = oldest.Since,
                ["reason"] = oldest.Reason.GetType().Name
            }));

    sealed record Wait(DateTimeOffset Since, TransientException Reason);
}

/// <summary>Inside the retry, around each attempt: writes down what the message is going to wait for.</summary>
sealed class WaitingFilter<T>(WaitingStatus status) : IFilter<ConsumeContext<T>> where T : class
{
    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        try
        {
            await next.Send(context);
        }
        catch (Exception exception) when (TransientException.Find(exception) is { } reason)
        {
            status.Waits(context.ReceiveContext, reason);
            if (reason != exception)
                throw reason;
            throw;
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("waiting");
}

/// <summary>
/// Runs on the receive pipeline, which is outside the retry. It sees each message once, whether it
/// was processed, ran out of attempts or went back to the broker.
/// </summary>
sealed class WaitIsOverFilter(WaitingStatus status) : IFilter<ReceiveContext>
{
    public async Task Send(ReceiveContext message, IPipe<ReceiveContext> next)
    {
        try
        {
            await next.Send(message);
        }
        finally
        {
            status.Leaves(message);
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("wait-is-over");
}
