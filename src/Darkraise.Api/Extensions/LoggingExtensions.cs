using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Darkraise.Api.Extensions;

/// <summary>
/// Extension methods for configuring logging with DarkraiseApiBuilder.
/// </summary>
public static class LoggingExtensions
{
    /// <summary>
    /// Configures logging with custom options.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <param name="configure">Logging configuration action.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder ConfigureLogging(this DarkraiseApiBuilder builder, Action<ILoggingBuilder> configure)
    {
        builder.Builder.Logging.ClearProviders();
        configure(builder.Builder.Logging);
        return builder;
    }

    /// <summary>
    /// Adds console logging.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <param name="minimumLevel">Minimum log level.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder WithConsoleLogging(
        this DarkraiseApiBuilder builder,
        LogLevel minimumLevel = LogLevel.Information
    )
    {
        builder.Builder.Logging.AddConsole();
        builder.Builder.Logging.SetMinimumLevel(minimumLevel);
        return builder;
    }

    /// <summary>
    /// Adds request logging middleware.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder WithRequestLogging(this DarkraiseApiBuilder builder)
    {
        builder.UseMiddleware(app =>
        {
            app.Use(
                async (context, next) =>
                {
                    var logger = context
                        .RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("Darkraise.Api.RequestLogging");

                    var start = DateTime.UtcNow;
                    logger.LogInformation("Request {Method} {Path} started", context.Request.Method, context.Request.Path);

                    await next();

                    var elapsed = DateTime.UtcNow - start;
                    logger.LogInformation(
                        "Request {Method} {Path} completed with {StatusCode} in {ElapsedMs}ms",
                        context.Request.Method,
                        context.Request.Path,
                        context.Response.StatusCode,
                        elapsed.TotalMilliseconds
                    );
                }
            );
        });

        return builder;
    }
}
