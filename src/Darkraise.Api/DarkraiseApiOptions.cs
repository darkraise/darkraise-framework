using Microsoft.AspNetCore.Cors.Infrastructure;

namespace Darkraise.Api;

/// <summary>
/// Configuration options for Darkraise API.
/// </summary>
public sealed class DarkraiseApiOptions
{
    /// <summary>
    /// Gets or sets the API title for Swagger documentation.
    /// </summary>
    public string Title { get; set; } = "Darkraise API";

    /// <summary>
    /// Gets or sets the API version.
    /// </summary>
    public string Version { get; set; } = "v1";

    /// <summary>
    /// Gets or sets whether Swagger and its UI are mapped. Null, the default, maps them only in the Development
    /// environment; true maps them in every environment; false in none.
    /// </summary>
    public bool? EnableSwagger { get; set; }

    /// <summary>
    /// Gets or sets whether to enable CORS.
    /// </summary>
    public bool EnableCors { get; set; }

    /// <summary>
    /// Gets or sets the CORS policy configuration.
    /// </summary>
    public Action<CorsOptions>? CorsConfiguration { get; set; }

    /// <summary>
    /// Gets or sets whether to enable health checks endpoint.
    /// </summary>
    public bool EnableHealthChecks { get; set; } = true;

    /// <summary>
    /// Gets or sets the health checks endpoint path.
    /// </summary>
    public string HealthChecksPath { get; set; } = "/health";

    /// <summary>
    /// Gets or sets whether to use detailed exception pages in development.
    /// </summary>
    public bool UseDeveloperExceptionPage { get; set; } = true;

    /// <summary>
    /// Gets or sets whether to enable HTTPS redirection.
    /// </summary>
    public bool UseHttpsRedirection { get; set; } = true;

    /// <summary>
    /// Gets or sets the JSON serializer options configuration.
    /// </summary>
    public Action<Microsoft.AspNetCore.Http.Json.JsonOptions>? JsonConfiguration { get; set; }
}
