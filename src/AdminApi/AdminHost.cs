using System.Text.Json;
using System.Text.Json.Serialization;
using AdminApi.Broker;
using AdminApi.Data;
using AdminApi.Failures;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ServiceDefaults;

namespace AdminApi;

public static class AdminHost
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddTelemetry("admin-api");
        builder.AddPostgres<ConsoleDbContext>();
        builder.AddRabbitMqOptions();
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<BrokerConnections>();
        builder.Services.AddLongLivedHttpClient<ManagementApi>();
        builder.Services.AddHostedService<FailureIntake>();
        builder.Services.AddHealthChecks();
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
        app.MapFailures();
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
