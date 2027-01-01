using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AdminApi.Failures;
using Microsoft.Extensions.Options;
using ServiceDefaults;

namespace AdminApi.Broker;

/// <summary>What the broker says about its queues.</summary>
public sealed class ManagementApi
{
    static readonly JsonSerializerOptions SnakeCase = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    readonly HttpClient _http;
    readonly string _host;

    public ManagementApi(HttpClient http, IOptions<RabbitMqOptions> options)
    {
        var rabbit = options.Value;
        _http = http;
        _http.BaseAddress = rabbit.Management;
        _http.Timeout = TimeSpan.FromSeconds(1.5);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{rabbit.Username}:{rabbit.Password}")));
        _host = Uri.EscapeDataString(rabbit.VirtualHost);
    }

    public async Task<IReadOnlyList<QueueDepth>> Queues(CancellationToken cancel)
    {
        var totals = Totals(cancel);
        var consumers = Get<Consumer>($"api/consumers/{_host}", cancel);
        await Task.WhenAll(totals, consumers);

        var readers = (await consumers).CountBy(consumer => consumer.Queue.Name).ToDictionary();
        return [.. (await totals).Select(queue => new QueueDepth(
            queue.Name, queue.MessagesReady, queue.MessagesUnacknowledged, readers.GetValueOrDefault(queue.Name)))];
    }

    public async Task<IEnumerable<string>> FailureQueues(CancellationToken cancel) =>
        (await Totals(cancel)).Select(queue => queue.Name).Where(name => FailedMessage.OriginOf(name) is not null);

    /// <summary>
    /// Without the statistics the counts come from the queue itself. With them they come from a
    /// table that is filled every five seconds, and the screen would show old numbers as current.
    /// </summary>
    Task<QueueTotals[]> Totals(CancellationToken cancel) =>
        Get<QueueTotals>($"api/queues/{_host}?disable_stats=true&enable_queue_totals=true", cancel);

    async Task<T[]> Get<T>(string path, CancellationToken cancel) => await _http.GetFromJsonAsync<T[]>(path, SnakeCase, cancel) ?? [];

    sealed record QueueTotals(string Name, int MessagesReady, int MessagesUnacknowledged);

    sealed record Consumer(QueueName Queue);

    sealed record QueueName(string Name);
}

/// <param name="Consumers">The broker takes up to five seconds to mention a new one.</param>
public sealed record QueueDepth(string Name, int MessagesReady, int MessagesUnacknowledged, int Consumers)
{
    public int Total => MessagesReady + MessagesUnacknowledged;
}
