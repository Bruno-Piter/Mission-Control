using MassTransit;
using NotifierWorker;
using ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.AddTelemetry("notifier-worker");
builder.AddMessaging(
    bus => bus.AddConsumer<BillingCompletedConsumer>(),
    (context, rabbit) => rabbit.ReceiveEndpoint("notifier-billingcompleted", queue =>
        queue.ConfigureConsumer<BillingCompletedConsumer>(context)));
builder.Services.AddHealthChecks();

var app = builder.Build();

app.MapHealth();
app.Run();
