using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace ServiceDefaults;

public static class Messaging
{
    public static void AddRabbitMqOptions(this IHostApplicationBuilder builder) =>
        builder.Services.AddOptions<RabbitMqOptions>()
            .BindConfiguration(RabbitMqOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();

    /// <param name="queue">The one queue this service reads, or null if it only publishes.</param>
    public static void AddMessaging(
        this IHostApplicationBuilder builder,
        string? queue = null,
        Action<IBusRegistrationConfigurator>? register = null)
    {
        builder.AddRabbitMqOptions();
        builder.Services.AddOptions<RetryOptions>().BindConfiguration(RetryOptions.Section);
        builder.Services.TryAddSingleton(TimeProvider.System);

        builder.Services.Configure<MassTransitHostOptions>(host =>
        {
            // A message waiting for its next attempt goes back to the queue instead of holding
            // the shutdown until Docker loses patience (10 s) and kills the process.
            host.ConsumerStopTimeout = TimeSpan.FromSeconds(3);
            host.StopTimeout = TimeSpan.FromSeconds(8);
        });

        if (queue is not null)
        {
            builder.Services.AddSingleton<WaitingStatus>();
            builder.Services.AddHealthChecks().AddCheck<WaitingStatus>("messages");
        }

        builder.Services.AddMassTransit(bus =>
        {
            bus.DisableUsageTelemetry();
            register?.Invoke(bus);

            bus.UsingRabbitMq((context, rabbit) =>
            {
                var options = context.GetRequiredService<IOptions<RabbitMqOptions>>().Value;
                rabbit.Host(options.Host, options.Port, options.VirtualHost, host =>
                {
                    host.Username(options.Username);
                    host.Password(options.Password);
                });

                if (queue is not null)
                    rabbit.ReceiveEndpoint(queue, endpoint => Configure(endpoint, context));
            });
        });
    }

    static void Configure(IRabbitMqReceiveEndpointConfigurator endpoint, IBusRegistrationContext context)
    {
        var retry = context.GetRequiredService<IOptions<RetryOptions>>().Value;

        endpoint.PrefetchCount = RetryOptions.AtOnce;
        endpoint.ConcurrentMessageLimit = RetryOptions.AtOnce;
        endpoint.UseMessageRetry(policy =>
        {
            policy.Handle<Exception>(exception => TransientException.Find(exception) is not null);
            policy.Interval((int)(retry.For / retry.Every), retry.Every);
        });
        endpoint.UseConsumeFilter(typeof(WaitingFilter<>), context);
        endpoint.ConfigureConsumers(context);
    }
}
