using RabbitMQ.Client;

namespace AdminApi.Broker;

/// <summary>Writes to a queue and only returns when the broker says it has the message.</summary>
public sealed class QueueWriter(BrokerConnections broker) : IAsyncDisposable
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    readonly SemaphoreSlim _turn = new(1);
    IConnection? _connection;
    IChannel? _channel;

    /// <exception cref="RabbitMQ.Client.Exceptions.PublishException">The broker gave the message back.</exception>
    public async Task Write(string queue, BasicProperties properties, byte[] body, CancellationToken cancel)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(Patience);

        await _turn.WaitAsync(deadline.Token);
        try
        {
            var channel = await Open(deadline.Token);

            // To the queue and not to the exchange of the event, where the services that had no
            // problem with the message would get it again. Mandatory, or a queue that no longer
            // exists would swallow it with a confirm.
            await channel.BasicPublishAsync(exchange: "", routingKey: queue, mandatory: true, properties, body, deadline.Token);
        }
        finally
        {
            _turn.Release();
        }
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

    public async ValueTask DisposeAsync()
    {
        await Close();
        _turn.Dispose();
    }
}
