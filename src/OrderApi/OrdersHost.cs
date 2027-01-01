using System.Text.Json;
using System.Text.Json.Serialization;
using MassTransit;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OrderApi.Data;
using ServiceDefaults;

namespace OrderApi;

public static class OrdersHost
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddTelemetry("order-api");
        builder.AddPostgres<OrdersDbContext>();
        builder.AddMessaging("orders-progress", bus =>
        {
            bus.AddConsumer<ProgressConsumer>();

            // Without the broker this service still accepts orders, so it is degraded and not
            // unhealthy. Restarting it or taking it out of rotation would only lose requests.
            bus.ConfigureHealthCheckOptions(health => health.MinimalFailureStatus = HealthStatus.Degraded);

            // Publish writes to the same transaction as the order. A background service sends it.
            bus.AddEntityFrameworkOutbox<OrdersDbContext>(outbox =>
            {
                outbox.UsePostgres();
                outbox.UseBusOutbox();
                outbox.QueryDelay = TimeSpan.FromSeconds(1);
                outbox.DisableInboxCleanupService();
            });
        });
        builder.Services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        builder.Services.AddProblemDetails();
        builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
            .WithOrigins("http://localhost:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()));
        configure?.Invoke(builder);

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseCors();
        app.MapHealth();
        app.MapOrders();
        return app;
    }
}
