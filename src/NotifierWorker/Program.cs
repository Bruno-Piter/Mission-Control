using MassTransit;
using NotifierWorker;
using ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddTelemetry("notifier-worker");
builder.AddMessaging("notifier-billingcompleted", bus => bus.AddConsumer<BillingCompletedConsumer>());

var app = builder.Build();

app.MapHealth();
app.Run();
