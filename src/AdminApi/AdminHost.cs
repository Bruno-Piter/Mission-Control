using System.Text.Json;
using System.Text.Json.Serialization;
using AdminApi.Broker;
using AdminApi.Data;
using AdminApi.Discarding;
using AdminApi.Failures;
using AdminApi.Resending;
using AdminApi.Situation;
using MassTransit;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ServiceDefaults;

namespace AdminApi;

public static class AdminHost
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddTelemetry("admin-api", polled: "/api/status");
        builder.AddPostgres<ConsoleDbContext>();
        builder.AddMessaging("console-reprocessed", bus =>
        {
            bus.AddConsumer<ReprocessedConsumer>();

            // The console keeps answering without the broker, because it has to say that the broker is away.
            bus.ConfigureHealthCheckOptions(health => health.MinimalFailureStatus = HealthStatus.Degraded);
        });
        builder.Services.AddSingleton<BrokerConnections>();
        builder.Services.AddSingleton<QueueWriter>();
        builder.Services.AddLongLivedHttpClient<ManagementApi>();
        builder.Services.AddLongLivedHttpClient<Neighbours>();
        builder.Services.AddOptions<ServiceAddresses>().BindConfiguration(ServiceAddresses.Section).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddHostedService<FailureIntake>();
        builder.Services.AddHostedService<ResendRunner>();
        builder.Services.AddSingleton<Sampler>();
        builder.Services.AddHostedService(services => services.GetRequiredService<Sampler>());
        builder.Services.AddProblemDetails();
        builder.Services.ConfigureHttpJsonOptions(json =>
            json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
        builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
            .WithOrigins("http://localhost:5173")
            .AllowAnyHeader()
            .AllowAnyMethod()));
        configure?.Invoke(builder);

        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseCors();
        app.MapHealth();
        app.MapGet("/api/status", (Sampler sampler) => sampler.Latest);
        app.MapFailures();
        app.MapResends();
        app.MapDiscards();
        app.MapGet("/queues", (ManagementApi management, CancellationToken cancel) => management.Queues(cancel));
        return app;
    }

    /// <summary>
    /// For clients that a background service keeps for as long as it runs. The factory replaces the
    /// handler every two minutes, and these would stay with the first one.
    /// </summary>
    static void AddLongLivedHttpClient<TClient>(this IServiceCollection services) where TClient : class =>
        services.AddHttpClient<TClient>()
            .UseSocketsHttpHandler((handler, _) => handler.PooledConnectionLifetime = TimeSpan.FromMinutes(2))
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
}
