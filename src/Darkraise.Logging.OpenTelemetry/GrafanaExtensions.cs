using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;

namespace Darkraise.Logging.OpenTelemetry;

/// <summary>
/// Extension methods for configuring Grafana-specific OpenTelemetry export.
/// </summary>
public static class GrafanaExtensions
{
    /// <summary>
    /// Default Grafana Cloud OTLP endpoint.
    /// </summary>
    public const string GrafanaCloudEndpoint = "https://otlp-gateway-prod-us-central-0.grafana.net/otlp";

    /// <summary>
    /// Adds OpenTelemetry logging configured for Grafana Cloud.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="serviceName">The service name.</param>
    /// <param name="instanceId">Your Grafana Cloud instance ID.</param>
    /// <param name="apiKey">Your Grafana Cloud API key.</param>
    /// <param name="endpoint">Optional custom endpoint (defaults to US Central).</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddGrafanaCloudLogging(
        this IServiceCollection services,
        string serviceName,
        string instanceId,
        string apiKey,
        string? endpoint = null
    )
    {
        var otlpEndpoint = endpoint ?? GrafanaCloudEndpoint;

        return services.AddOpenTelemetryLogging(
            serviceName,
            options =>
            {
                options.AddOtlpExporter(exporterOptions =>
                {
                    exporterOptions.Endpoint = new Uri(otlpEndpoint);
                    exporterOptions.Protocol = OtlpExportProtocol.HttpProtobuf;
                    exporterOptions.Headers =
                        $"Authorization=Basic {Convert.ToBase64String(
                    System.Text.Encoding.UTF8.GetBytes($"{instanceId}:{apiKey}"))}";
                });
            }
        );
    }

    /// <summary>
    /// Adds OpenTelemetry logging configured for a local Grafana/Tempo/Loki stack.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="serviceName">The service name.</param>
    /// <param name="otlpEndpoint">The local OTLP collector endpoint (e.g., http://localhost:4317).</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddLocalGrafanaLogging(
        this IServiceCollection services,
        string serviceName,
        string otlpEndpoint = "http://localhost:4317"
    )
    {
        return services.AddOpenTelemetryLoggingWithOtlp(serviceName, otlpEndpoint);
    }
}
