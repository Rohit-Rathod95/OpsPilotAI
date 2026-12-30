using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace OpsPilot.API.Observability;

public static class ObservabilityExtensions
{
    public static IServiceCollection AddOpsPilotObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var consoleExporterEnabled =
            configuration.GetValue<bool>(
                "Observability:ConsoleExporterEnabled",
                false);

        services.AddOpenTelemetry()
            .ConfigureResource(resource =>
                resource.AddService(
                    serviceName: "OpsPilot.API",
                    serviceVersion: "0.1.0"))

            .WithTracing(tracing =>
            {
                tracing
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddSource("OpsPilot.AI");

                if (consoleExporterEnabled)
                {
                    tracing.AddConsoleExporter();
                }
            })

            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddMeter("OpsPilot.AI");

                if (consoleExporterEnabled)
                {
                    metrics.AddConsoleExporter();
                }
            });

        return services;
    }
}