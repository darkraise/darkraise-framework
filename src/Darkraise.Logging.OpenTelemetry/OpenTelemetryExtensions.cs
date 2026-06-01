using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;

namespace Darkraise.Logging.OpenTelemetry;

/// <summary>
/// Extension methods for integrating OpenTelemetry with Darkraise logging.
/// </summary>
public static class OpenTelemetryExtensions
{
    /// <summary>
    /// Adds OpenTelemetry logging to the service collection with OTLP export.
    /// Supports export to Grafana, Jaeger, and other OTLP-compatible backends.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="serviceName">The service name for telemetry.</param>
    /// <param name="configure">Optional action to further configure OpenTelemetry.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddOpenTelemetryLogging(
        this IServiceCollection services,
        string serviceName,
        Action<OpenTelemetryLoggerOptions>? configure = null
    )
    {
        services.AddLogging(builder =>
        {
            builder.AddOpenTelemetry(options =>
            {
                options.SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(serviceName));

                configure?.Invoke(options);
            });
        });

        return services;
    }

    /// <summary>
    /// Adds OpenTelemetry logging with OTLP exporter.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="serviceName">The service name.</param>
    /// <param name="otlpEndpoint">The OTLP endpoint URL.</param>
    /// <param name="protocol">The OTLP protocol (gRPC or HTTP).</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddOpenTelemetryLoggingWithOtlp(
        this IServiceCollection services,
        string serviceName,
        string otlpEndpoint,
        OtlpExportProtocol protocol = OtlpExportProtocol.Grpc
    )
    {
        return services.AddOpenTelemetryLogging(
            serviceName,
            options =>
            {
                options.AddOtlpExporter(exporterOptions =>
                {
                    exporterOptions.Endpoint = new Uri(otlpEndpoint);
                    exporterOptions.Protocol = protocol;
                });
            }
        );
    }

    /// <summary>
    /// Adds OpenTelemetry logging with console exporter (for development/debugging).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="serviceName">The service name.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddOpenTelemetryLoggingWithConsole(this IServiceCollection services, string serviceName)
    {
        return services.AddOpenTelemetryLogging(
            serviceName,
            options =>
            {
                options.AddConsoleExporter();
            }
        );
    }

    /// <summary>
    /// Adds OpenTelemetry logging to the logging builder with OTLP export.
    /// </summary>
    /// <param name="builder">The logging builder.</param>
    /// <param name="serviceName">The service name.</param>
    /// <param name="otlpEndpoint">The OTLP endpoint URL.</param>
    /// <param name="protocol">The OTLP protocol.</param>
    /// <returns>The logging builder for chaining.</returns>
    public static ILoggingBuilder AddOpenTelemetryWithOtlp(
        this ILoggingBuilder builder,
        string serviceName,
        string otlpEndpoint,
        OtlpExportProtocol protocol = OtlpExportProtocol.Grpc
    )
    {
        builder.AddOpenTelemetry(options =>
        {
            options.SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(serviceName));

            options.AddOtlpExporter(exporterOptions =>
            {
                exporterOptions.Endpoint = new Uri(otlpEndpoint);
                exporterOptions.Protocol = protocol;
            });
        });

        return builder;
    }

    /// <summary>
    /// Configures the Darkraise logging builder to include trace context automatically.
    /// </summary>
    /// <param name="builder">The Darkraise logging builder.</param>
    /// <returns>The logging builder for chaining.</returns>
    public static SimpleLoggerFactoryBuilder EnrichWithTraceContext(this SimpleLoggerFactoryBuilder builder)
    {
        return builder.AddEnricher(new TraceContextEnricher());
    }
}
