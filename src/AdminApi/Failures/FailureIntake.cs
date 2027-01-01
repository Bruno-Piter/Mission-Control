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

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(LookForQueuesEvery);
        string? reason = null;
        do
        {
            try
            {
                await using var connection = await broker.Connect("failure-intake", stoppingToken);
                reason = null;
                await ReadWhileOpen(connection, timer, stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Said once, and not at every attempt of a long outage.
                if (exception.Message != reason)
                    NotReading(reason = exception.Message);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    async Task ReadWhileOpen(IConnection connection, PeriodicTimer timer, CancellationToken stop)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stop);
        await channel.BasicQosAsync(0, prefetchCount: 20, global: false, stop);
        var reading = new HashSet<string>();

        do
        {
            foreach (var queue in await management.FailureQueues(stop))
            {
                if (!reading.Add(queue))
                    continue;

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, delivery) => Keep(channel, queue, delivery, stop);
                await channel.BasicConsumeAsync(queue, autoAck: false, consumer, stop);
            }
        }
        while (channel.IsOpen && await timer.WaitForNextTickAsync(stop));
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
