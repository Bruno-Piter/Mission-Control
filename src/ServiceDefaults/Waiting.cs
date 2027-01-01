using MassTransit;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ServiceDefaults;

/// <summary>
/// Since when messages have been waiting for something outside this service, and for what. The
/// broker cannot tell: an idle consumer, a slow one and one stuck behind an outage look the same.
/// </summary>
public sealed class WaitingStatus(TimeProvider clock) : IHealthCheck
{
    volatile Wait? _wait;

    public void Record(Exception? failure)
    {
        var reason = TransientException.Find(failure);
        _wait = reason is null ? null : new Wait(_wait?.Since ?? clock.GetUtcNow(), reason);
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(_wait is not { } wait
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded(wait.Reason.Message, data: new Dictionary<string, object>
            {
                ["since"] = wait.Since,
                ["reason"] = wait.Reason.GetType().Name
            }));

    sealed record Wait(DateTimeOffset Since, Exception Reason);
}

sealed class WaitingFilter<T>(WaitingStatus status) : IFilter<ConsumeContext<T>> where T : class
{
    public async Task Send(ConsumeContext<T> context, IPipe<ConsumeContext<T>> next)
    {
        try
        {
            await next.Send(context);
            status.Record(null);
        }
        catch (Exception exception)
        {
            status.Record(exception);
            throw;
        }
    }

    public void Probe(ProbeContext context) => context.CreateFilterScope("waiting");
}
