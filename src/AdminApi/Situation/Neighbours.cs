using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace AdminApi.Situation;

public sealed class ServiceAddresses
{
    public const string Section = "Services";

    [Required]
    public Uri OrderApi { get; set; } = new("http://127.0.0.1:8081");

    [Required]
    public Uri BillingWorker { get; set; } = new("http://127.0.0.1:5010");

    [Required]
    public Uri NotifierWorker { get; set; } = new("http://127.0.0.1:5020");

    /// <summary>Only in a demo. Without it there is no simulation bar.</summary>
    public Uri? PaymentSimulator { get; set; }

    /// <summary>Goes to the browser in a link, so it has to work from outside the containers.</summary>
    [Required]
    public Uri Jaeger { get; set; } = new("http://localhost:16686");

    public Uri Of(Stage stage) =>
        stage == Stage.Orders ? OrderApi
        : stage == Stage.Billing ? BillingWorker
        : NotifierWorker;

    public Uri? Trace(string? id) => id is null ? null : new Uri(Jaeger, $"trace/{id}");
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

    /// <summary>Null when order-api answers that there is no such order.</summary>
    public async Task<OrderAnswer?> Order(Guid id, CancellationToken cancel)
    {
        using var answer = await _http.GetAsync(new Uri(_addresses.OrderApi, $"orders/{id}"), cancel);
        if (answer.StatusCode is HttpStatusCode.NotFound)
            return null;

        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadFromJsonAsync<OrderAnswer>(cancel);
    }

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

    /// <summary>For endpoints that need another service: 503 when that one does not answer, instead of 500.</summary>
    public static async ValueTask<object?> AwayIsUnavailable(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return Results.Problem("A service that is needed to answer this is not answering.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}

public sealed record OrderAnswer(
    Guid Id,
    string CustomerId,
    decimal Amount,
    string PaymentMethod,
    string Status,
    DateTimeOffset AcceptedAt,
    string? TraceId,
    IReadOnlyList<OrderStep> Steps);

public sealed record OrderStep(string Kind, DateTimeOffset At, string? Detail);
