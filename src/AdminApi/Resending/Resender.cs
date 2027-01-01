using System.Text.Json;
using AdminApi.Broker;
using AdminApi.Data;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using ServiceDefaults;

namespace AdminApi.Resending;

public enum ResendResult
{
    Sent,

    /// <summary>Somebody else settled it, or is resending it right now.</summary>
    NotOpen,

    /// <summary>The broker gave the message back: the queue it came from no longer exists.</summary>
    QueueMissing
}

/// <summary>Puts one failed message back in the queue it came from.</summary>
public sealed class Resender(ConsoleDbContext db, QueueWriter writer, TimeProvider clock)
{
    /// <summary>
    /// The row stays locked until the broker confirms. Dying halfway rolls it back to open, and
    /// then the message may already be in the queue. Resending it is still safe: consumers handle
    /// the same message twice without repeating its effect.
    /// </summary>
    public async Task<ResendResult> Resend(Guid id, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);

        var failure = await db.Failures
            .FromSql($"SELECT * FROM failures WHERE id = {id} AND status = 'Open' FOR UPDATE SKIP LOCKED")
            .SingleOrDefaultAsync(cancel);
        if (failure is null)
            return ResendResult.NotOpen;

        failure.TimesResent++;
        try
        {
            await writer.Write(failure.Queue, PropertiesOf(failure), failure.Body, cancel);
        }
        catch (PublishException exception) when (exception.IsReturn)
        {
            return ResendResult.QueueMissing;
        }

        failure.Status = FailureStatus.Resent;
        failure.Events.Add(new FailureEvent { At = clock.GetUtcNow(), Kind = FailureEventKind.Resent });
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return ResendResult.Sent;
    }

    static BasicProperties PropertiesOf(Failure failure)
    {
        // Everything the message had, the trace included, except what describes the failure itself.
        var headers = JsonSerializer.Deserialize<Dictionary<string, string?>>(failure.Headers)!
            .Where(header => !header.Key.StartsWith("MT-Fault-", StringComparison.Ordinal)
                && !header.Key.StartsWith("MT-Host-", StringComparison.Ordinal)
                && header.Key is not "MT-Reason")
            .ToDictionary(header => header.Key, object? (header) => header.Value);
        headers[ResendHeaders.FailureId] = failure.Id.ToString();
        headers[ResendHeaders.Times] = failure.TimesResent;

        return new BasicProperties
        {
            MessageId = failure.MessageKey.StartsWith("sha256:", StringComparison.Ordinal) ? null : failure.MessageKey,
            CorrelationId = failure.CorrelationId,
            ContentType = failure.ContentType,
            Persistent = true,
            Headers = headers
        };
    }
}
