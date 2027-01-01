using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddTelemetry("admin-api");
builder.AddRabbitMqOptions();
builder.Services.AddHealthChecks();
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
    .WithOrigins("http://localhost:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));
builder.Services.AddHttpClient("rabbitmq-mgmt", (services, client) =>
{
    var rabbit = services.GetRequiredService<IOptions<RabbitMqOptions>>().Value;
    var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{rabbit.Username}:{rabbit.Password}"));
    client.BaseAddress = rabbit.Management;
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
});

var app = builder.Build();

app.UseCors();
app.MapHealth();

app.MapGet("/health", () => Results.Ok(new { service = "admin-api", status = "ok", now = DateTimeOffset.UtcNow }));

// List queues via RabbitMQ Management API
app.MapGet("/queues", async (IHttpClientFactory factory) =>
{
    var client = factory.CreateClient("rabbitmq-mgmt");
    // default vhost "/": url encoded is %2F
    var res = await client.GetAsync("/api/queues/%2F");
    if (!res.IsSuccessStatusCode)
    {
        return Results.Problem($"RabbitMQ management responded {res.StatusCode}", statusCode: (int)res.StatusCode);
    }
    var json = await res.Content.ReadAsStringAsync();
    using var doc = JsonDocument.Parse(json);
    var list = new List<object>();
    foreach (var q in doc.RootElement.EnumerateArray())
    {
        string name = q.GetProperty("name").GetString() ?? "";
        int messages = q.TryGetProperty("messages", out var m) ? m.GetInt32() : 0;
        int ready = q.TryGetProperty("messages_ready", out var mr) ? mr.GetInt32() : 0;
        int unacked = q.TryGetProperty("messages_unacknowledged", out var mu) ? mu.GetInt32() : 0;
        list.Add(new { name, messages, messages_ready = ready, messages_unacknowledged = unacked });
    }
    return Results.Ok(list);
});

// Replay messages from *_error to original queue
app.MapPost("/dlq/replay", async (string queue, int? count, IOptions<RabbitMqOptions> rabbit) =>
{
    if (string.IsNullOrWhiteSpace(queue) || !queue.EndsWith("_error", StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "Provide ?queue=<endpoint>_error" });

    var factory = new ConnectionFactory
    {
        HostName = rabbit.Value.Host,
        Port = rabbit.Value.Port,
        VirtualHost = rabbit.Value.VirtualHost,
        UserName = rabbit.Value.Username,
        Password = rabbit.Value.Password
    };

    var originalQueue = queue[..^("_error".Length)];
    var toReplay = count.GetValueOrDefault(10);
    var moved = 0;

    await using var conn = await factory.CreateConnectionAsync();
    await using var ch = await conn.CreateChannelAsync();

    for (var i = 0; i < toReplay; i++)
    {
        var msg = await ch.BasicGetAsync(queue, autoAck: false);
        if (msg is null) break;

        var props = new BasicProperties
        {
            ContentType = msg.BasicProperties.ContentType,
            CorrelationId = msg.BasicProperties.CorrelationId,
            Headers = msg.BasicProperties.Headers,
            MessageId = msg.BasicProperties.MessageId,
            Type = msg.BasicProperties.Type
        };

        await ch.BasicPublishAsync(exchange: "", routingKey: originalQueue, mandatory: false, basicProperties: props, body: msg.Body);
        await ch.BasicAckAsync(msg.DeliveryTag, multiple: false);
        moved++;
    }

    return Results.Ok(new { from = queue, to = originalQueue, replayed = moved, requested = toReplay });
})
.WithDescription("Replays messages from MassTransit *_error queue back to original. Example: POST /dlq/replay?queue=billing-ordercreated_error&count=10");

app.Run();
