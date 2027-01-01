using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AdminApi;
using BillingWorker;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NotifierWorker;
using Npgsql;
using OrderApi;
using PaymentSimulator;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace IntegrationTests.Support;

/// <summary>
/// One test's slice of a real broker and a real database: a virtual host, a database per service,
/// and the services themselves, running in this process on free ports. The default addresses are
/// the ones docker compose publishes.
/// </summary>
public sealed class Sandbox : IAsyncDisposable
{
    static readonly Uri Broker = new(Environment.GetEnvironmentVariable("TEST_RABBITMQ") ?? "amqp://mission:mission@127.0.0.1:5672");
    static readonly Uri Management = new(Environment.GetEnvironmentVariable("TEST_RABBITMQ_MANAGEMENT") ?? "http://127.0.0.1:15672");
    static readonly NpgsqlConnectionStringBuilder Database = new(
        Environment.GetEnvironmentVariable("TEST_POSTGRES") ?? "Host=127.0.0.1;Username=mission;Password=mission");

    static readonly string[] Login = Broker.UserInfo.Split(':');
    // The broker closes a connection after 5 s without a request, and HttpClient does not repeat
    // a PUT that meets the closing. So no connection is used twice.
    static readonly HttpClient Admin = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.Zero })
    {
        BaseAddress = Management,
        DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Broker.UserInfo))) }
    };

    // Refuses connections, which is what a service that is not running does.
    public const string Nowhere = "http://127.0.0.1:1";

    readonly string _name = $"test-{Guid.NewGuid():N}"[..13];
    readonly Dictionary<string, string> _addresses = [];
    readonly List<WebApplication> _services = [];
    readonly List<Wire> _wires = [];
    readonly HashSet<string> _databases = [];
    readonly IBusControl _bus;
    WebApplication _provider = null!;

    Sandbox() => _bus = Bus.Factory.CreateUsingRabbitMq(rabbit =>
        rabbit.Host(Broker.Host, (ushort)Broker.Port, _name, host =>
        {
            host.Username(Login[0]);
            host.Password(Login[1]);
        }));

    public static async Task<Sandbox> Create(bool providerIgnoresKeys = false)
    {
        var sandbox = new Sandbox();
        using var created = await Admin.PutAsJsonAsync($"api/vhosts/{sandbox._name}", new { });
        created.EnsureSuccessStatusCode();

        sandbox._provider = await sandbox.Start(SimulatorHost.Build, "PaymentSimulator", new() { ["IgnoreKeys"] = providerIgnoresKeys.ToString() });
        await sandbox._bus.StartAsync();
        return sandbox;
    }

    /// <summary>Warnings and errors of every service in this sandbox.</summary>
    public TestLog Log { get; } = new();

    public Switchboard Provider => _provider.Services.GetRequiredService<Switchboard>();

    public LedgerTotals Ledger => _provider.Services.GetRequiredService<Ledger>().Totals();

    public Task<WebApplication> StartOrders(Action<WebApplicationBuilder>? configure = null, Wire? broker = null, Wire? database = null) =>
        Start(OrdersHost.Build, "OrderApi", Settings("orders", broker, database), configure);

    public Task<WebApplication> StartBilling(
        Action<WebApplicationBuilder>? configure = null, Wire? broker = null, Wire? database = null, Wire? provider = null)
    {
        var settings = Settings("billing", broker, database);
        if (provider is not null)
            settings["PaymentProvider:Url"] = $"http://{Wire.Host}:{provider.Port}";
        return Start(BillingHost.Build, "BillingWorker", settings, configure);
    }

    public Task<WebApplication> StartNotifier(Action<WebApplicationBuilder>? configure = null, Wire? broker = null, Wire? database = null) =>
        Start(NotifierHost.Build, "NotifierWorker", Settings("notices", broker, database), configure);

    /// <summary>Knows the services that were started before it. The others do not answer.</summary>
    public Task<WebApplication> StartConsole(
        Action<WebApplicationBuilder>? configure = null, Wire? broker = null, Wire? database = null, Wire? management = null)
    {
        var settings = Settings("console", broker, database);
        foreach (var service in new[] { "OrderApi", "BillingWorker", "NotifierWorker", "PaymentSimulator" })
            settings[$"Services:{service}"] = _addresses.GetValueOrDefault(service, Nowhere);
        if (management is not null)
            settings["RabbitMQ:Management"] = $"http://{Wire.Host}:{management.Port}";
        return Start(AdminHost.Build, "AdminApi", settings, configure);
    }

    /// <summary>A connection that can be cut while a service is using it.</summary>
    public Wire WireToBroker() => Keep(new Wire(Broker.Host, Broker.Port));

    public Wire WireToManagement() => Keep(new Wire(Management.Host, Management.Port));

    public Wire WireToDatabase() => Keep(new Wire(Database.Host!, Database.Port));

    public Wire WireToProvider() => Keep(new Wire(Wire.Host, new Uri(_provider.Urls.First()).Port));

    public Task Publish(object message) => _bus.Publish(message);

    /// <summary>Drops something into a queue without going through any library that knows the contracts.</summary>
    public async Task Send(string queue, byte[] body, BasicProperties? properties = null)
    {
        await using var connection = await Connect();
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true));
        await channel.BasicPublishAsync("", queue, mandatory: true, properties ?? new BasicProperties(), body);
    }

    /// <summary>Subscribes the way any other service would and remembers what arrives.</summary>
    public async Task<Subscription<T>> Subscribe<T>() where T : class
    {
        var subscription = new Subscription<T>();
        await _bus.ConnectReceiveEndpoint(new TemporaryEndpointDefinition(), null, queue => queue.Handler<T>(subscription.Add)).Ready;
        return subscription;
    }

    /// <summary>Messages ready in a queue, or null when nobody has declared it.</summary>
    public async Task<uint?> Depth(string queue)
    {
        await using var connection = await Connect();
        await using var channel = await connection.CreateChannelAsync();
        try
        {
            return (await channel.QueueDeclarePassiveAsync(queue)).MessageCount;
        }
        catch (OperationInterruptedException)
        {
            return null;
        }
    }

    /// <summary>Messages without an ack, the ones already delivered included.</summary>
    public async Task<int> Left(params string[] queues)
    {
        // Asked this way, without the statistics, the broker gets the numbers from each queue.
        var all = await Admin.GetFromJsonAsync<JsonElement>($"api/queues/{_name}?disable_stats=true&enable_queue_totals=true");
        return all.EnumerateArray()
            .Where(one => queues.Contains(one.GetProperty("name").GetString()))
            .Sum(one => one.GetProperty("messages_ready").GetInt32() + one.GetProperty("messages_unacknowledged").GetInt32());
    }

    /// <summary>Takes the next message out of a queue, as it is on the wire.</summary>
    public async Task<BasicGetResult?> Take(string queue)
    {
        await using var connection = await Connect();
        await using var channel = await connection.CreateChannelAsync();
        return await channel.BasicGetAsync(queue, autoAck: true);
    }

    public async Task Delete(string queue)
    {
        await using var connection = await Connect();
        await using var channel = await connection.CreateChannelAsync();
        await channel.QueueDeleteAsync(queue);
    }

    public async Task<T> Scalar<T>(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString($"{_name}-{database}", null));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Waits until a statement in this database is stuck behind a row that another one holds.</summary>
    public Task SomebodyWaitsForARow(string database) => Eventually.Is(
        async () => await Scalar<long>(database, "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") > 0,
        () => $"somebody to wait for a row in {database}");

    public async ValueTask DisposeAsync()
    {
        await Task.WhenAll(_services.Select(async service =>
        {
            await service.StopAsync();
            await service.DisposeAsync();
        }));
        await _bus.StopAsync();
        foreach (var wire in _wires)
            await wire.DisposeAsync();

        // All at once: each drop waits for a checkpoint, and this way they share it.
        await Task.WhenAll([Admin.DeleteAsync($"api/vhosts/{_name}"), .. _databases.Select(Drop)]);
    }

    static async Task Drop(string database)
    {
        await using var server = new NpgsqlConnection(ConnectionString("postgres", null));
        await server.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", server);
        await drop.ExecuteNonQueryAsync();
    }

    Task<IConnection> Connect() => new ConnectionFactory { Uri = new Uri(Broker, _name) }.CreateConnectionAsync();

    async Task<WebApplication> Start(
        Func<string[], Action<WebApplicationBuilder>?, WebApplication> build,
        string name,
        Dictionary<string, string?> settings,
        Action<WebApplicationBuilder>? configure = null)
    {
        var service = build([], builder =>
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders().AddProvider(Log);
            builder.Configuration.AddInMemoryCollection(settings);
            // An event published before the queue exists would go nowhere.
            builder.Services.Configure<MassTransitHostOptions>(host => host.WaitUntilStarted = true);
            configure?.Invoke(builder);
        });
        _services.Add(service);
        await service.StartAsync();
        _addresses[name] = service.Urls.First();
        return service;
    }

    Dictionary<string, string?> Settings(string service, Wire? broker, Wire? database)
    {
        var name = $"{_name}-{service}";
        _databases.Add(name);
        return new Dictionary<string, string?>
        {
            ["RabbitMQ:Host"] = broker is null ? Broker.Host : Wire.Host,
            ["RabbitMQ:Port"] = $"{broker?.Port ?? Broker.Port}",
            ["RabbitMQ:VirtualHost"] = _name,
            ["RabbitMQ:Username"] = Login[0],
            ["RabbitMQ:Password"] = Login[1],
            ["RabbitMQ:Management"] = Management.ToString(),
            ["ConnectionStrings:Postgres"] = ConnectionString(name, database),
            ["PaymentProvider:Url"] = _provider.Urls.First(),
            ["Retry:Every"] = "00:00:00.200",
            ["Retry:For"] = "00:01:00"
        };
    }

    static string ConnectionString(string name, Wire? through) => new NpgsqlConnectionStringBuilder(Database.ConnectionString)
    {
        Database = name,
        Host = through is null ? Database.Host : Wire.Host,
        Port = through?.Port ?? Database.Port
    }.ConnectionString;

    Wire Keep(Wire wire)
    {
        _wires.Add(wire);
        return wire;
    }
}
