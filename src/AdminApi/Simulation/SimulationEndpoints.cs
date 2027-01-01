using AdminApi.Situation;
using Microsoft.Extensions.Options;
using OpenTelemetry.Trace;

namespace AdminApi.Simulation;

/// <summary>
/// The buttons of the demo. They only exist when the address of a simulator is configured, and no
/// other part of the console knows about them.
/// </summary>
public static class SimulationEndpoints
{
    public static void AddSimulation(this WebApplicationBuilder builder)
    {
        builder.Services.AddLongLivedHttpClient<Simulator>();
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddSource(Simulator.Traces.Name));
    }

    public static void MapSimulation(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<ServiceAddresses>>().Value.PaymentSimulator is null)
            return;

        var simulation = app.MapGroup("/api/simulation").AddEndpointFilter(Neighbours.AwayIsUnavailable);
        simulation.MapGet("", (Simulator simulator, CancellationToken cancel) => simulator.State(cancel));
        simulation.MapPost("", Run);
    }

    static async Task<IResult> Run(SimulationRequest request, Simulator simulator, CancellationToken cancel)
    {
        if (!await simulator.Switch(request.Scenario, cancel))
            return Results.Problem($"There is no scenario called {request.Scenario}.", statusCode: StatusCodes.Status400BadRequest);

        // Back to normal is the fix being deployed. What failed before it still has to be resent.
        var orders = request.Scenario == "normal" ? [] : await simulator.SendOrders(cancel);
        return Results.Accepted(value: new { orders });
    }
}

public sealed record SimulationRequest(string Scenario);
