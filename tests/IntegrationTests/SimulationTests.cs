using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using AdminApi.Simulation;
using IntegrationTests.Support;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace IntegrationTests;

public sealed class SimulationTests
{
    [Fact]
    public async Task When_the_answers_are_lost_every_order_is_still_charged_once_and_nobody_has_to_do_anything()
    {
        await using var sandbox = await Sandbox.Create();
        var orders = await sandbox.StartOrders();
        await sandbox.StartBilling();
        await sandbox.StartNotifier();
        var console = await sandbox.StartConsole();

        using var answer = await console.Post("api/simulation", new SimulationRequest("lostAnswer"));
        Assert.Equal(HttpStatusCode.Accepted, answer.StatusCode);

        await Eventually.Is(
            async () => await orders.GetTotals() is { Accepted: 12, Charged: 11, Declined: 1 },
            () => "11 orders charged and one declined");
        var (scenario, ledger) = await console.Read<SimulationState>("api/simulation");
        Assert.Equal("lostAnswer", scenario);
        Assert.Equal((11, 0), (ledger.Charged, ledger.DoubleCharges));
        Assert.Equal(24, ledger.Calls);
        Assert.Empty(await console.GetGroups());
    }

    [Fact]
    public async Task Each_simulated_order_is_recorded_in_a_trace_of_its_own()
    {
        var recorder = new Recorder();
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartOrders(order => order.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(recorder)));
        await sandbox.StartBilling();
        var console = await sandbox.StartConsole();

        using var answer = await console.Post("api/simulation", new SimulationRequest("offline"));

        // The id is written down even when nobody records the trace, and then the link to it opens nothing.
        var traces = await sandbox.Scalar<string[]>("orders", "SELECT array_agg(DISTINCT trace_id) FROM orders");
        Assert.Equal(12, traces.Length);
        await Eventually.Is(() => Task.FromResult(traces.All(recorder.Traces.Contains)), () => "the traces to be recorded");
    }

    [Fact]
    public async Task The_statement_counts_the_calls_that_a_provider_out_of_service_turned_away()
    {
        await using var sandbox = await Sandbox.Create();
        await sandbox.StartOrders();
        await sandbox.StartBilling();
        var console = await sandbox.StartConsole();

        using var answer = await console.Post("api/simulation", new SimulationRequest("offline"));

        await Eventually.Is(
            async () => (await console.Read<SimulationState>("api/simulation")).Ledger is { Calls: > 0, Charged: 0 },
            () => "the calls of the first attempts");
    }

    [Fact]
    public async Task A_scenario_that_does_not_exist_is_refused_before_any_order_is_sent()
    {
        await using var sandbox = await Sandbox.Create();
        var orders = await sandbox.StartOrders();
        var console = await sandbox.StartConsole();

        using var answer = await console.Post("api/simulation", new SimulationRequest("meteor"));

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Equal(0, (await orders.GetTotals()).Accepted);
    }

    [Fact]
    public async Task Without_a_simulator_there_is_nothing_to_break()
    {
        await using var sandbox = await Sandbox.Create();
        var console = await sandbox.StartConsole(builder => builder.Configuration["Services:PaymentSimulator"] = null);

        using var answer = await console.Post("api/simulation", new SimulationRequest("offline"));

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
    }

    sealed class Recorder : BaseProcessor<Activity>
    {
        public ConcurrentBag<string> Traces { get; } = [];

        public override void OnEnd(Activity span) => Traces.Add(span.TraceId.ToString());
    }
}
