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
            // Windows takes two seconds to report that nobody is listening on a port. With less than that,
            // a provider that is not running would look like one that may have charged.
            http.Timeout = TimeSpan.FromSeconds(3);
        });
        configure?.Invoke(builder);

        var app = builder.Build();
        app.MapHealth();
        return app;
    }
}
