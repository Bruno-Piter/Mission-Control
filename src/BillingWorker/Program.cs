using MassTransit;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using BillingWorker;
using BillingWorker.Data;

var builder = Host.CreateApplicationBuilder(args);

// DbContext (SQLite) for idempotency
builder.Services.AddDbContext<BillingDbContext>(opt =>
    opt.UseSqlite("Data Source=billing.db"));

// OpenTelemetry
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t
        .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService("billing-worker"))
        .AddHttpClientInstrumentation()
        .AddSource("MassTransit")
        .AddOtlpExporter()
    );

// MassTransit
builder.Services.AddMassTransit(bus =>
{
    bus.AddConsumer<OrderCreatedConsumer>();
    var transport = Environment.GetEnvironmentVariable("TRANSPORT") ?? "RABBITMQ";
    if (transport.Equals("RABBITMQ", StringComparison.OrdinalIgnoreCase))
    {
        bus.UsingRabbitMq((ctx, cfg) =>
        {
            var host = Environment.GetEnvironmentVariable("RABBITMQ__HOST") ?? "localhost";
            var username = Environment.GetEnvironmentVariable("RABBITMQ__USERNAME") ?? "guest";
            var password = Environment.GetEnvironmentVariable("RABBITMQ__PASSWORD") ?? "guest";
            cfg.Host(host, "/", h =>
            {
                h.Username(username);
                h.Password(password);
            });

            cfg.ReceiveEndpoint("billing-ordercreated", e =>
            {
                e.ConfigureConsumer<OrderCreatedConsumer>(ctx);
            });
        });
    }
    else
    {
        throw new NotSupportedException("Only RABBITMQ transport is wired in this starter.");
    }
});

var host = builder.Build();

// Ensure database
using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
    db.Database.EnsureCreated();
}

await host.RunAsync();
