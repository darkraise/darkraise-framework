using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;
using SerilogILogger = Serilog.ILogger;
using DkLogLevel = Darkraise.Logging.LogLevel;

namespace Darkraise.Logging.Serilog;

/// <summary>
/// Extension methods for integrating Serilog with Darkraise logging.
/// </summary>
public static class SerilogExtensions
{
    /// <summary>
    /// Adds a Serilog sink to the Darkraise logging configuration.
    /// </summary>
    /// <param name="builder">The logging builder.</param>
    /// <param name="serilogLogger">The Serilog logger to use.</param>
    /// <param name="minimumLevel">The minimum log level.</param>
    /// <param name="disposeLogger">Whether to dispose the logger when the sink is disposed.</param>
    /// <returns>The logging builder for chaining.</returns>
    public static SimpleLoggerFactoryBuilder AddSerilogSink(
        this SimpleLoggerFactoryBuilder builder,
        SerilogILogger serilogLogger,
        DkLogLevel minimumLevel = DkLogLevel.Trace,
        bool disposeLogger = false)
    {
        return builder.AddSink(new SerilogSink(serilogLogger, minimumLevel, disposeLogger));
    }

    /// <summary>
    /// Adds a Serilog sink using the static Log.Logger.
    /// </summary>
    /// <param name="builder">The logging builder.</param>
    /// <param name="minimumLevel">The minimum log level.</param>
    /// <returns>The logging builder for chaining.</returns>
    public static SimpleLoggerFactoryBuilder AddSerilogSink(
        this SimpleLoggerFactoryBuilder builder,
        DkLogLevel minimumLevel = DkLogLevel.Trace)
    {
        return builder.AddSerilogSink(Log.Logger, minimumLevel);
    }

    /// <summary>
    /// Adds a Darkraise enricher to a Serilog configuration.
    /// </summary>
    /// <param name="config">The Serilog logger configuration.</param>
    /// <param name="enricher">The Darkraise enricher to adapt.</param>
    /// <returns>The Serilog configuration for chaining.</returns>
    public static LoggerConfiguration WithDarkraiseEnricher(
        this LoggerConfiguration config,
        ILogEnricher enricher)
    {
        return config.Enrich.With(new SerilogEnricherAdapter(enricher));
    }

    /// <summary>
    /// Adds Serilog as the logging provider for Microsoft.Extensions.Logging.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Action to configure Serilog.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddSerilogLogging(
        this IServiceCollection services,
        Action<LoggerConfiguration> configure)
    {
        var config = new LoggerConfiguration();
        configure(config);
        var logger = config.CreateLogger();

        Log.Logger = logger;

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(logger, dispose: true);
        });

        return services;
    }

    /// <summary>
    /// Adds Serilog to the logging builder.
    /// </summary>
    /// <param name="builder">The logging builder.</param>
    /// <param name="configure">Action to configure Serilog.</param>
    /// <returns>The logging builder for chaining.</returns>
    public static ILoggingBuilder AddSerilog(
        this ILoggingBuilder builder,
        Action<LoggerConfiguration> configure)
    {
        var config = new LoggerConfiguration();
        configure(config);
        var logger = config.CreateLogger();

        Log.Logger = logger;
        builder.AddSerilog(logger, dispose: true);

        return builder;
    }
}
