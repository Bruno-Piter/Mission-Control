using BillingWorker.Data;
using MassTransit;
using ServiceDefaults;

namespace BillingWorker;

public static class BillingHost
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.AddTelemetry("billing-worker");
        builder.AddPostgres<BillingDbContext>();
        builder.AddMessaging("billing-ordercreated", bus => bus.AddConsumer<OrderCreatedConsumer>());
        builder.Services.AddHttpClient<PaymentProvider>((services, http) =>
        {
            http.BaseAddress = services.GetRequiredService<IConfiguration>().GetValue<Uri>("PaymentProvider:Url");
            http.Timeout = TimeSpan.FromSeconds(2);
        });
        configure?.Invoke(builder);

        var app = builder.Build();
        app.MapHealth();
        return app;
    }
}
