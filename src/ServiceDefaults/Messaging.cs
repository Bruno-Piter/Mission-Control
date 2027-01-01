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

                // An event that no queue receives is confirmed by the broker and dropped. Mandatory
                // brings it back as an error. It is set on publish because the outbox saves the
                // message properties at that point and puts them back, as they were, when it sends.
                rabbit.ConfigurePublish(pipe => pipe.UseExecute(message => message.Mandatory = true));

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
        // Nobody subscribes to Fault<T> here. The broker would give it back, and the failed message
        // would never make it to the error queue.
        endpoint.PublishFaults = false;
        endpoint.ConfigureReceive(receive => receive.UseFilter(new WaitIsOverFilter(context.GetRequiredService<WaitingStatus>())));
        endpoint.UseConsumeFilter(typeof(ResentFilter<>), context);
        endpoint.UseMessageRetry(policy =>
        {
            policy.Handle<TransientException>();
            policy.Interval((int)(retry.For / retry.Every), retry.Every);
        });
        endpoint.UseConsumeFilter(typeof(WaitingFilter<>), context);
        endpoint.ConfigureConsumers(context);
    }
}
