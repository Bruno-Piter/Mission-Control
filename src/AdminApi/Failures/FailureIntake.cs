using System.Collections.Concurrent;
using AdminApi.Broker;
using AdminApi.Data;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace AdminApi.Failures;

/// <summary>
/// Moves failures from the broker to the database. A message is acknowledged only after its
/// row is committed, so at any moment there is a copy in the queue, in the table, or in both.
/// </summary>
public sealed partial class FailureIntake(
    IServiceScopeFactory scopes, BrokerConnections broker, ManagementApi management, TimeProvider clock, ILogger<FailureIntake> log) : BackgroundService
{
    static readonly TimeSpan LookForQueuesEvery = TimeSpan.FromSeconds(1);
    static readonly TimeSpan WaitForDatabase = TimeSpan.FromSeconds(5);

    string? _complaint;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(LookForQueuesEvery);
        do
        {
            try
            {
                await using var connection = await broker.Connect("failure-intake", stoppingToken);
                await ReadWhileOpen(connection, timer, stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                Complain(exception.Message);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    async Task ReadWhileOpen(IConnection connection, PeriodicTimer timer, CancellationToken stop)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stop);
        await channel.BasicQosAsync(0, prefetchCount: 20, global: false, stop);
        var reading = new ConcurrentDictionary<string, bool>();

        do
        {
            try
            {
                foreach (var queue in await management.FailureQueues(stop))
                {
                    if (!reading.TryAdd(queue, true))
                        continue;

                    var consumer = new AsyncEventingBasicConsumer(channel);
                    consumer.ReceivedAsync += (_, delivery) => Keep(channel, queue, delivery, stop);
                    // A queue that was deleted takes its reader with it, and the next failure creates it again.
                    consumer.UnregisteredAsync += (_, _) => Task.FromResult(reading.TryRemove(queue, out var _));
                    await channel.BasicConsumeAsync(queue, autoAck: false, consumer, stop);
                }

                _complaint = null;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested)
            {
                // Without the list no new queue is found. The ones already being read do not depend on it.
                Complain(exception.Message);
            }
        }
        while (channel.IsOpen && await timer.WaitForNextTickAsync(stop));
    }

    /// <summary>Logged once per outage, however many attempts it takes.</summary>
    void Complain(string reason)
    {
        if (reason != _complaint)
            NotReading(_complaint = reason);
    }

    async Task Keep(IChannel channel, string queue, BasicDeliverEventArgs delivery, CancellationToken stop)
    {
        try
        {
            var failed = FailedMessage.Read(queue, delivery.BasicProperties, delivery.Body.ToArray(), clock.GetUtcNow());

            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ConsoleDbContext>().Keep(failed, stop);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stop);
        }
        catch (Exception exception) when (!stop.IsCancellationRequested && channel.IsOpen)
        {
            NotStored(queue, exception.Message);

            // Without the pause the broker would hand it over again at once, for as long as the outage lasts.
            await Task.Delay(WaitForDatabase, stop);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, stop);
        }
    }

    [LoggerMessage(LogLevel.Warning, "Not reading failures from the broker: {Reason}")]
    partial void NotReading(string reason);

    [LoggerMessage(LogLevel.Warning, "A failure from {Queue} could not be stored and goes back to it: {Reason}")]
    partial void NotStored(string queue, string reason);
}
