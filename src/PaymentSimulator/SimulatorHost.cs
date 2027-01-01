using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using ServiceDefaults;

namespace PaymentSimulator;

/// <summary>Stands in for the payment provider, so its failures can be switched on by hand.</summary>
public static class SimulatorHost
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddTelemetry("payment-simulator", polled: "/simulation");
        builder.Services.AddHealthChecks();
        builder.Services.AddSingleton(new Switchboard());
        builder.Services.AddSingleton(services =>
            new Ledger(services.GetRequiredService<IConfiguration>().GetValue<bool>("IgnoreKeys")));
        builder.Services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        configure?.Invoke(builder);

        var app = builder.Build();
        app.MapHealth();

        app.MapPost("/charges", Charge);
        app.MapGet("/simulation", (Switchboard switchboard, Ledger ledger) =>
            new SimulationState(switchboard.Scenario, ledger.Totals()));
        app.MapPut("/simulation", (SimulationChange change, Switchboard switchboard) =>
        {
            switchboard.Scenario = change.Scenario;
            return Results.NoContent();
        });

        return app;
    }

    static IResult Charge(ChargeRequest request, HttpContext context, Switchboard switchboard, Ledger ledger)
    {
        if (context.Request.Headers["Idempotency-Key"] is not [{ Length: > 0 } key])
            return Results.Problem("Idempotency-Key is required", statusCode: StatusCodes.Status400BadRequest);

        switch (switchboard.Scenario)
        {
            case Scenario.Offline:
                ledger.TurnAway();
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

            case Scenario.ContractChanged:
                var answer = ledger.Charge(key, request);
                return Results.Ok(new { result = new { state = answer.Status, id = answer.Reference } });

            case Scenario.LostAnswer when switchboard.FirstTime(key):
                ledger.Charge(key, request);
                context.Abort();
                return Results.Empty;

            default:
                return Results.Ok(ledger.Charge(key, request));
        }
    }
}

public sealed class Switchboard
{
    readonly ConcurrentDictionary<string, bool> _dropped = new();
    volatile Scenario _scenario;

    public Scenario Scenario
    {
        get => _scenario;
        set => _scenario = value;
    }

    public bool FirstTime(string key) => _dropped.TryAdd(key, true);
}

public sealed record SimulationState(Scenario Scenario, LedgerTotals Ledger);

public sealed record SimulationChange(Scenario Scenario);
