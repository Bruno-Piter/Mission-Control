using RabbitMQ.Client;

namespace AdminApi.Broker;

/// <summary>Writes to a queue and only returns when the broker says it has the message. For one caller at a time.</summary>
public sealed class QueueWriter(BrokerConnections broker) : IAsyncDisposable
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    IConnection? _connection;
    IChannel? _channel;

    /// <exception cref="RabbitMQ.Client.Exceptions.PublishException">The broker gave the message back.</exception>
    public async Task Write(string queue, BasicProperties properties, byte[] body, CancellationToken cancel)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(Patience);

        var channel = await Open(deadline.Token);

        // Straight to the queue. Through the exchange of the event, the services that had no problem
        // with the message would get it again. Mandatory, or a queue that no longer exists would
        // swallow it with a confirm.
        await channel.BasicPublishAsync(exchange: "", routingKey: queue, mandatory: true, properties, body, deadline.Token);
    }

    async Task<IChannel> Open(CancellationToken cancel)
    {
        if (_channel is { IsOpen: true } open)
            return open;

        await Close();
        _connection = await broker.Connect("resend", cancel);

        // Both default to false, and without them a publish returns before the broker answers.
        _channel = await _connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancel);
        return _channel;
    }

    async Task Close()
    {
        if (_channel is not null)
            await _channel.DisposeAsync();
        if (_connection is not null)
            await _connection.DisposeAsync();
    }

    public async ValueTask DisposeAsync() => await Close();
}
