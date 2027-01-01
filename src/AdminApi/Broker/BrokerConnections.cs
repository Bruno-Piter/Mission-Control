using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using ServiceDefaults;

namespace AdminApi.Broker;

/// <summary>
/// Plain connections to the broker. Failures are read and resent without MassTransit because they
/// may no longer fit any contract.
/// </summary>
public sealed class BrokerConnections(IOptions<RabbitMqOptions> options)
{
    readonly ConnectionFactory _factory = new()
    {
        HostName = options.Value.Host,
        Port = options.Value.Port,
        VirtualHost = options.Value.VirtualHost,
        UserName = options.Value.Username,
        Password = options.Value.Password,
        // Each caller has its own loop that connects again.
        AutomaticRecoveryEnabled = false
    };

    public Task<IConnection> Connect(string purpose, CancellationToken cancel) =>
        _factory.CreateConnectionAsync($"admin-api {purpose}", cancel);
}
