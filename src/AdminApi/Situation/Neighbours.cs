using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace AdminApi.Situation;

public sealed class ServiceAddresses
{
    public const string Section = "Services";

    [Required]
    public Uri OrderApi { get; set; } = new("http://127.0.0.1:5000");

    [Required]
    public Uri BillingWorker { get; set; } = new("http://127.0.0.1:5010");

    [Required]
    public Uri NotifierWorker { get; set; } = new("http://127.0.0.1:5020");

    public Uri Of(Stage stage) =>
        stage == Stage.Orders ? OrderApi
        : stage == Stage.Billing ? BillingWorker
        : NotifierWorker;
}

public sealed class Neighbours
{
    readonly HttpClient _http;
    readonly ServiceAddresses _addresses;

    public Neighbours(HttpClient http, IOptions<ServiceAddresses> addresses)
    {
        _http = http;
        _http.Timeout = TimeSpan.FromSeconds(1.5);
        _addresses = addresses.Value;
    }

    public Task<OrderTotals?> OrderTotals(CancellationToken cancel) =>
        _http.GetFromJsonAsync<OrderTotals>(new Uri(_addresses.OrderApi, "orders/summary"), cancel);

    /// <summary>
    /// Any answer means that the process is there, a 503 included. The body says whether its
    /// messages are waiting for something.
    /// </summary>
    public async Task<ServiceHealth?> Health(Stage stage, CancellationToken cancel)
    {
        using var answer = await _http.GetAsync(new Uri(_addresses.Of(stage), "health/ready"), cancel);
        using var report = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(cancel));

        foreach (var check in report.RootElement.GetProperty("checks").EnumerateArray())
        {
            var data = check.GetProperty("data");
            if (data.TryGetProperty("since", out var since) && data.TryGetProperty("reason", out var reason))
                return new ServiceHealth(new Wait(since.GetDateTimeOffset(), reason.GetString()!));
        }

        return new ServiceHealth();
    }
}
