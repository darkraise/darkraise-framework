using Microsoft.AspNetCore.Builder;

namespace Darkraise.Api;

/// <summary>
/// Entry point for creating Darkraise API applications.
/// </summary>
public static class DarkraiseApi
{
    /// <summary>
    /// Creates a new API builder with default configuration.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <returns>A configured DarkraiseApiBuilder.</returns>
    public static DarkraiseApiBuilder CreateBuilder(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        return new DarkraiseApiBuilder(builder);
    }

    /// <summary>
    /// Creates a new API builder with custom WebApplicationBuilder options.
    /// </summary>
    /// <param name="options">WebApplication options.</param>
    /// <returns>A configured DarkraiseApiBuilder.</returns>
    public static DarkraiseApiBuilder CreateBuilder(WebApplicationOptions options)
    {
        var builder = WebApplication.CreateBuilder(options);
        return new DarkraiseApiBuilder(builder);
    }

    /// <summary>
    /// Creates and runs an API with the specified configuration.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <param name="configure">Configuration action for the API builder.</param>
    /// <example>
    /// <code>
    /// DarkraiseApi.Run(args, api => api
    ///     .WithTitle("My API")
    ///     .WithSwagger()
    ///     .WithCorsAllowAny()
    ///     .MapEndpoints(app => app.MapGet("/", () => "Hello!")));
    /// </code>
    /// </example>
    public static void Run(string[] args, Action<DarkraiseApiBuilder> configure)
    {
        var builder = CreateBuilder(args);
        configure(builder);
        builder.Run();
    }

    /// <summary>
    /// Creates and runs an API asynchronously with the specified configuration.
    /// </summary>
    /// <param name="args">Command line arguments.</param>
    /// <param name="configure">Configuration action for the API builder.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static Task RunAsync(
        string[] args,
        Action<DarkraiseApiBuilder> configure,
        CancellationToken cancellationToken = default
    )
    {
        var builder = CreateBuilder(args);
        configure(builder);
        return builder.RunAsync(cancellationToken);
    }
}
