using BillingWorker;
using BillingWorker.Data;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddTelemetry("billing-worker");
builder.AddMessaging(
    bus => bus.AddConsumer<OrderCreatedConsumer>(),
    (context, rabbit) => rabbit.ReceiveEndpoint("billing-ordercreated", queue =>
        queue.ConfigureConsumer<OrderCreatedConsumer>(context)));
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<BillingDbContext>(options => options.UseSqlite("Data Source=billing.db"));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<BillingDbContext>().Database.EnsureCreated();
}

app.MapHealth();
app.Run();
