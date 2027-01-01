using System.Diagnostics;
using System.Net;
using AdminApi.Situation;
using Microsoft.Extensions.Options;

namespace AdminApi.Simulation;

/// <summary>Breaks the payment provider on purpose and sends orders through it.</summary>
public sealed class Simulator
{
    public static readonly ActivitySource Traces = new("MissionControl.Simulation");

    /// <summary>The provider always refuses this one.</summary>
    const string DeclinedCard = "card-without-limit";

    static readonly decimal[] Amounts = [129.90m, 89m, 349.50m, 59.90m, 210m, 1299m, 42.75m, 178.30m, 499.90m, 75m, 264.40m, 318.20m];

    readonly HttpClient _http;
    readonly Uri _simulation;
    readonly Uri _orders;

    public Simulator(HttpClient http, IOptions<ServiceAddresses> addresses)
    {
        _http = http;
        _http.Timeout = TimeSpan.FromSeconds(4);
        _simulation = new Uri(addresses.Value.PaymentSimulator!, "simulation");
        _orders = new Uri(addresses.Value.OrderApi, "orders/");
    }

    public Task<SimulationState?> State(CancellationToken cancel) => _http.GetFromJsonAsync<SimulationState>(_simulation, cancel);

    /// <returns>False when the simulator does not know this scenario.</returns>
    public async Task<bool> Switch(string scenario, CancellationToken cancel)
    {
        using var answer = await _http.PutAsJsonAsync(_simulation, new { scenario }, cancel);
        if (answer.StatusCode is HttpStatusCode.BadRequest)
            return false;

        answer.EnsureSuccessStatusCode();
        return true;
    }

    /// <summary>One of them has a card that is always declined, so that the totals also show a refusal.</summary>
    public Task<Guid[]> SendOrders(CancellationToken cancel) =>
        Task.WhenAll(Amounts.Select((amount, index) =>
            Send(new { customerId = $"cliente-{index + 1:00}", amount, paymentMethod = amount > 1000 ? DeclinedCard : "card" }, cancel)));

    async Task<Guid> Send(object order, CancellationToken cancel)
    {
        var id = Guid.CreateVersion7();

        // Otherwise they would all belong to the trace of the click that sent them. And a call that
        // starts a trace by itself is taken for polling and not recorded.
        Activity.Current = null;
        using var trace = Traces.StartActivity("simulated order");
        using var answer = await _http.PutAsJsonAsync(new Uri(_orders, $"{id}"), order, cancel);
        answer.EnsureSuccessStatusCode();
        return id;
    }
}

public sealed record SimulationState(string Scenario, SimulationLedger Ledger);

public sealed record SimulationLedger(int Calls, int Charged, int DoubleCharges);
