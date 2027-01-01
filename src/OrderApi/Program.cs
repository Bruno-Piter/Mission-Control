using MassTransit;
using OrderApi;
using ServiceDefaults;
using Shared.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.AddTelemetry("order-api");
builder.AddMessaging();
builder.Services.AddHealthChecks();
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
    .WithOrigins("http://localhost:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

app.UseCors();
app.MapHealth();

app.MapGet("/", () => Results.Ok(new { name = "Order API", status = "ok" }));

app.MapPost("/orders", async (OrderRequest req, IPublishEndpoint publisher) =>
{
    var correlationId = Guid.NewGuid().ToString("N");
    var evt = new OrderCreated(
        OrderId: req.OrderId ?? Guid.NewGuid().ToString("N"),
        CustomerId: req.CustomerId ?? "unknown",
        Amount: req.Amount,
        OccurredAtUtc: DateTimeOffset.UtcNow,
        CorrelationId: correlationId
    );

    await publisher.Publish(evt);
    return Results.Accepted($"/orders/{evt.OrderId}", new { evt.OrderId, evt.CorrelationId });
});

app.Run();
