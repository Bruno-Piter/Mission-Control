using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace ServiceDefaults;

public static class Telemetry
{
    /// <param name="polled">A path that is read all the time. It gets no traces.</param>
    public static void AddTelemetry(this WebApplicationBuilder builder, string service, string polled = "/health")
    {
        // The console asks every second and shows the answer. Here it would be a stack trace a second
        // for as long as the broker is away.
        builder.Logging.AddFilter("Microsoft.Extensions.Diagnostics.HealthChecks", LogLevel.None);

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(service))
            .WithTracing(tracing =>
            {
                tracing
                    .SetSampler(new ParentBasedSampler(new DropPollingLoops()))
                    .AddAspNetCoreInstrumentation(options =>
                        options.Filter = context => !(HttpMethods.IsGet(context.Request.Method)
                            && (context.Request.Path.StartsWithSegments("/health") || context.Request.Path.StartsWithSegments(polled))))
                    .AddHttpClientInstrumentation()
                    .AddSource("MassTransit");

                if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
                    tracing.AddOtlpExporter();
            });
    }

    /// <summary>
    /// A client span with no parent comes from a background loop (queue depths, health). There is
    /// one every second and nothing to learn from it.
    /// </summary>
    sealed class DropPollingLoops : Sampler
    {
        public override SamplingResult ShouldSample(in SamplingParameters span) =>
            new(span.Kind != ActivityKind.Client);
    }
}
