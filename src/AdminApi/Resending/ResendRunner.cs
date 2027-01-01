using System.Text.Json;
using AdminApi.Broker;
using AdminApi.Data;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using ServiceDefaults;

namespace AdminApi.Resending;

/// <summary>
/// Puts failed messages back in the queues they came from, one at a time. All it knows is in the
/// database, so a resend that was interrupted goes on as soon as this service is back.
/// </summary>
public sealed partial class ResendRunner(
    IServiceScopeFactory scopes, QueueWriter writer, TimeProvider clock, ILogger<ResendRunner> log) : BackgroundService
{
    static readonly TimeSpan LookForWorkEvery = TimeSpan.FromSeconds(0.5);
    static readonly TimeSpan PauseAfterError = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                while (await SendNext(stoppingToken))
                {
                }

                await Task.Delay(LookForWorkEvery, stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                Interrupted(exception.Message);
                await Task.Delay(PauseAfterError, stoppingToken);
            }
        }
    }

    /// <summary>
    /// One transaction per message, open until the broker confirms. Without a confirm, because this
    /// process died or the broker is holding its publishers back, the message stays pending and is
    /// sent again, and the earlier copies may still get there. Consumers handle the same message
    /// twice without repeating its effect.
    /// </summary>
    async Task<bool> SendNext(CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConsoleDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);

        // By position and only then by age, so that a single test message does not wait behind a
        // group of thousands.
        var item = await db.ResendItems
            .FromSql($"SELECT * FROM resend_items WHERE state = 'Pending' ORDER BY position, resend_id LIMIT 1 FOR UPDATE SKIP LOCKED")
            .SingleOrDefaultAsync(cancel);
        if (item is null)
        {
            // Again here, because two consoles can take the last two messages of a resend at the same
            // time, and then each of them still sees the other one pending.
            await db.FinishResends(clock.GetUtcNow(), cancel);
            await transaction.CommitAsync(cancel);
            return false;
        }

        var failure = await db.Failures
            .FromSql($"SELECT * FROM failures WHERE id = {item.FailureId} AND status = 'Open' FOR UPDATE")
            .SingleOrDefaultAsync(cancel);
        item.State = failure is null ? ResendItemState.Skipped : await Send(failure, cancel);
        if (item.State is ResendItemState.Sent)
            item.TimesResent = failure!.TimesResent;

        await db.SaveChangesAsync(cancel);
        await db.FinishResends(clock.GetUtcNow(), cancel);
        await transaction.CommitAsync(cancel);
        return true;
    }

    async Task<ResendItemState> Send(Failure failure, CancellationToken cancel)
    {
        var times = failure.TimesResent + 1;
        // Taken before the publish, because the order can be charged before the confirm arrives.
        var at = clock.GetUtcNow();
        try
        {
            await writer.Write(failure.Queue, PropertiesOf(failure, times), failure.Body, cancel);
        }
        catch (PublishException exception) when (exception.IsReturn)
        {
            return ResendItemState.Refused;
        }

        failure.Status = FailureStatus.Resent;
        failure.TimesResent = times;
        failure.Events.Add(new FailureEvent { At = at, Kind = FailureEventKind.Resent, TimesResent = times });
        return ResendItemState.Sent;
    }

    static BasicProperties PropertiesOf(Failure failure, int times)
    {
        // The headers go back as text, the trace included, without the ones that describe the failure.
        var headers = JsonSerializer.Deserialize<Dictionary<string, string?>>(failure.Headers)!
            .Where(header => !header.Key.StartsWith("MT-Fault-", StringComparison.Ordinal)
                && !header.Key.StartsWith("MT-Host-", StringComparison.Ordinal)
                && header.Key is not "MT-Reason")
            .ToDictionary(header => header.Key, object? (header) => header.Value);
        headers[ResendHeaders.FailureId] = failure.Id.ToString();
        headers[ResendHeaders.Times] = times;

        return new BasicProperties
        {
            MessageId = failure.MessageKey.StartsWith("sha256:", StringComparison.Ordinal) ? null : failure.MessageKey,
            CorrelationId = failure.CorrelationId,
            ContentType = failure.ContentType,
            Persistent = true,
            Headers = headers
        };
    }

    [LoggerMessage(LogLevel.Warning, "Resending is on hold, whatever is left stays pending: {Reason}")]
    partial void Interrupted(string reason);
}
