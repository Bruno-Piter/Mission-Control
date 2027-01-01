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
    var order = new OrderCreated(
        OrderId: req.OrderId ?? Guid.CreateVersion7(),
        CustomerId: req.CustomerId ?? "unknown",
        Amount: req.Amount,
        PaymentMethod: req.PaymentMethod ?? "card",
        OccurredAtUtc: DateTimeOffset.UtcNow);

    await publisher.Publish(order);
    return Results.Accepted($"/orders/{order.OrderId}", new { order.OrderId, order.CorrelationId });
});

app.Run();
