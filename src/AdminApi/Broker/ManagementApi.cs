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
    readonly string _queues;

    public ManagementApi(HttpClient http, IOptions<RabbitMqOptions> options)
    {
        var rabbit = options.Value;
        _http = http;
        _http.BaseAddress = rabbit.Management;
        _http.Timeout = TimeSpan.FromSeconds(1.5);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{rabbit.Username}:{rabbit.Password}")));
        _queues = $"api/queues/{Uri.EscapeDataString(rabbit.VirtualHost)}?columns=name,messages_ready,messages_unacknowledged,consumers";
    }

    public async Task<IReadOnlyList<QueueDepth>> Queues(CancellationToken cancel) =>
        await _http.GetFromJsonAsync<QueueDepth[]>(_queues, SnakeCase, cancel) ?? [];

    public async Task<IEnumerable<string>> FailureQueues(CancellationToken cancel) =>
        (await Queues(cancel)).Select(queue => queue.Name).Where(name => FailedMessage.OriginOf(name) is not null);
}

public sealed record QueueDepth(string Name, int MessagesReady, int MessagesUnacknowledged, int Consumers);
