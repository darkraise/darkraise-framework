using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Darkraise.Api;

/// <summary>
/// Writes health check responses as JSON.
/// </summary>
internal static class HealthCheckResponseWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static Task WriteResponse(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";

        // The health endpoint is typically anonymous, and exception messages routinely name
        // hosts, connection strings and file paths. Only expose them outside Production.
        var includeErrorDetail =
            context.RequestServices.GetService(typeof(IHostEnvironment)) is IHostEnvironment environment
            && !environment.IsProduction();

        var response = new
        {
            Status = report.Status.ToString(),
            Duration = report.TotalDuration.TotalMilliseconds,
            Checks = report.Entries.Select(e => new
            {
                Name = e.Key,
                Status = e.Value.Status.ToString(),
                Duration = e.Value.Duration.TotalMilliseconds,
                Description = e.Value.Description,
                Error = includeErrorDetail ? e.Value.Exception?.Message
                : e.Value.Exception is null ? null
                : "unhealthy",
            }),
        };

        return context.Response.WriteAsync(JsonSerializer.Serialize(response, JsonOptions));
    }
}
