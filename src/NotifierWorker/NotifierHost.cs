using MassTransit;
using NotifierWorker.Data;
using ServiceDefaults;

namespace NotifierWorker;

public static class NotifierHost
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddTelemetry("notifier-worker");
        builder.AddPostgres<NoticesDbContext>();
        builder.AddMessaging("notifier-billingcompleted", bus => bus.AddConsumer<BillingCompletedConsumer>());
        configure?.Invoke(builder);

        var app = builder.Build();
        app.MapHealth();
        return app;
    }
}
