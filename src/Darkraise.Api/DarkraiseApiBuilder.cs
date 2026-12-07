using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi.Models;

namespace Darkraise.Api;

/// <summary>
/// Builder for configuring Darkraise API applications.
/// </summary>
public sealed class DarkraiseApiBuilder
{
    private readonly WebApplicationBuilder _builder;
    private readonly DarkraiseApiOptions _options = new();
    private readonly List<Action<IEndpointRouteBuilder>> _endpointConfigurations = [];
    private readonly List<Action<WebApplication>> _middlewareConfigurations = [];

    internal DarkraiseApiBuilder(WebApplicationBuilder builder)
    {
        _builder = builder;
    }

    /// <summary>
    /// Gets the underlying WebApplicationBuilder.
    /// </summary>
    public WebApplicationBuilder Builder => _builder;

    /// <summary>
    /// Gets the service collection for dependency injection.
    /// </summary>
    public IServiceCollection Services => _builder.Services;

    /// <summary>
    /// Gets the configuration.
    /// </summary>
    public IConfiguration Configuration => _builder.Configuration;

    /// <summary>
    /// Gets the host environment.
    /// </summary>
    public IHostEnvironment Environment => _builder.Environment;

    /// <summary>
    /// Configures the API options.
    /// </summary>
    public DarkraiseApiBuilder Configure(Action<DarkraiseApiOptions> configure)
    {
        configure(_options);
        return this;
    }

    /// <summary>
    /// Sets the API title for Swagger documentation.
    /// </summary>
    public DarkraiseApiBuilder WithTitle(string title)
    {
        _options.Title = title;
        return this;
    }

    /// <summary>
    /// Sets the API version.
    /// </summary>
    public DarkraiseApiBuilder WithVersion(string version)
    {
        _options.Version = version;
        return this;
    }

    /// <summary>
    /// Maps Swagger and its UI in every environment, or in none when <paramref name="enable"/> is false. Without
    /// this call they are mapped only in the Development environment.
    /// </summary>
    public DarkraiseApiBuilder WithSwagger(bool enable = true)
    {
        _options.EnableSwagger = enable;
        return this;
    }

    /// <summary>
    /// Enables CORS with the specified configuration.
    /// </summary>
    public DarkraiseApiBuilder WithCors(Action<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>? configure = null)
    {
        _options.EnableCors = true;
        _options.CorsConfiguration = configure;
        return this;
    }

    /// <summary>
    /// Enables CORS allowing any origin (development only).
    /// </summary>
    public DarkraiseApiBuilder WithCorsAllowAny()
    {
        return WithCors(opts => opts.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));
    }

    /// <summary>
    /// Enables health checks endpoint.
    /// </summary>
    public DarkraiseApiBuilder WithHealthChecks(string path = "/health")
    {
        _options.EnableHealthChecks = true;
        _options.HealthChecksPath = path;
        return this;
    }

    /// <summary>
    /// Disables health checks.
    /// </summary>
    public DarkraiseApiBuilder WithoutHealthChecks()
    {
        _options.EnableHealthChecks = false;
        return this;
    }

    /// <summary>
    /// Configures JSON serialization options.
    /// </summary>
    public DarkraiseApiBuilder WithJsonOptions(Action<Microsoft.AspNetCore.Http.Json.JsonOptions> configure)
    {
        _options.JsonConfiguration = configure;
        return this;
    }

    /// <summary>
    /// Configures JSON with common defaults (camelCase, enums as strings, ignore nulls).
    /// </summary>
    public DarkraiseApiBuilder WithJsonDefaults()
    {
        return WithJsonOptions(opts =>
        {
            opts.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            opts.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            opts.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });
    }

    /// <summary>
    /// Disables HTTPS redirection.
    /// </summary>
    public DarkraiseApiBuilder WithoutHttpsRedirection()
    {
        _options.UseHttpsRedirection = false;
        return this;
    }

    /// <summary>
    /// Adds custom endpoint configuration.
    /// </summary>
    public DarkraiseApiBuilder MapEndpoints(Action<IEndpointRouteBuilder> configure)
    {
        _endpointConfigurations.Add(configure);
        return this;
    }

    /// <summary>
    /// Adds custom middleware configuration.
    /// </summary>
    public DarkraiseApiBuilder UseMiddleware(Action<WebApplication> configure)
    {
        _middlewareConfigurations.Add(configure);
        return this;
    }

    /// <summary>
    /// Builds the configured WebApplication.
    /// </summary>
    public WebApplication Build()
    {
        ConfigureServices();
        var app = _builder.Build();
        ConfigureMiddleware(app);
        return app;
    }

    /// <summary>
    /// Builds and runs the application.
    /// </summary>
    public void Run()
    {
        Build().Run();
    }

    /// <summary>
    /// Builds and runs the application asynchronously.
    /// </summary>
    public Task RunAsync(CancellationToken cancellationToken = default)
    {
        return Build().RunAsync(cancellationToken);
    }

    private void ConfigureServices()
    {
        // JSON configuration
        if (_options.JsonConfiguration is not null)
        {
            _builder.Services.Configure(_options.JsonConfiguration);
        }

        // CORS
        if (_options.EnableCors)
        {
            if (_options.CorsConfiguration is not null)
            {
                _builder.Services.AddCors(_options.CorsConfiguration);
            }
            else
            {
                _builder.Services.AddCors();
            }
        }

        // Swagger
        if (_options.EnableSwagger ?? _builder.Environment.IsDevelopment())
        {
            _builder.Services.AddEndpointsApiExplorer();
            _builder.Services.AddSwaggerGen(opts =>
            {
                opts.SwaggerDoc(_options.Version, new OpenApiInfo { Title = _options.Title, Version = _options.Version });
            });
        }

        // Health checks
        if (_options.EnableHealthChecks)
        {
            _builder.Services.AddHealthChecks();
        }

        // Problem details for error handling
        _builder.Services.AddProblemDetails();
    }

    private void ConfigureMiddleware(WebApplication app)
    {
        // Exception handling
        if (_options.UseDeveloperExceptionPage && app.Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }
        else
        {
            app.UseExceptionHandler();
        }

        // HTTPS redirection
        if (_options.UseHttpsRedirection)
        {
            app.UseHttpsRedirection();
        }

        // CORS
        if (_options.EnableCors)
        {
            app.UseCors();
        }

        // Custom middleware
        foreach (var configure in _middlewareConfigurations)
        {
            configure(app);
        }

        // Swagger
        if (_options.EnableSwagger ?? app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI(opts =>
            {
                opts.SwaggerEndpoint($"/swagger/{_options.Version}/swagger.json", $"{_options.Title} {_options.Version}");
            });
        }

        // Health checks
        if (_options.EnableHealthChecks)
        {
            app.MapHealthChecks(
                _options.HealthChecksPath,
                new HealthCheckOptions { ResponseWriter = HealthCheckResponseWriter.WriteResponse }
            );
        }

        // Custom endpoints
        foreach (var configure in _endpointConfigurations)
        {
            configure(app);
        }
    }
}
