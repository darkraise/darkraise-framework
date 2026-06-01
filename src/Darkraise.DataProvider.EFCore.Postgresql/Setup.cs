using System.Data.Common;
using Darkraise.DataProvider.EFCore.Providers;
using Darkraise.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Darkraise.DataProvider.EFCore.Postgresql;

/// <summary>
/// PostgreSQL database provider implementation.
/// </summary>
public sealed class PostgresProvider : IDatabaseProvider
{
    /// <summary>
    /// Gets the singleton instance of the PostgreSQL provider.
    /// </summary>
    public static PostgresProvider Instance { get; } = new();

    private PostgresProvider() { }

    /// <inheritdoc />
    public string Name => "Postgres";

    /// <inheritdoc />
    public void Configure(DbContextOptionsBuilder builder, string connectionString)
    {
        builder.UseNpgsql(connectionString);
    }

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString)
    {
        return new NpgsqlConnection(connectionString);
    }
}

/// <summary>
/// Extension methods for configuring PostgreSQL with BoundedContext.
/// </summary>
public static class Setup
{
    /// <summary>
    /// Configures the builder to use PostgreSQL.
    /// </summary>
    public static BoundedContextBuilder<TContext> UsePostgres<TContext>(this BoundedContextBuilder<TContext> builder)
        where TContext : class, IBoundedContext
    {
        return builder.UseProvider(PostgresProvider.Instance);
    }

    /// <summary>
    /// Adds a bounded context using PostgreSQL with the specified connection string.
    /// </summary>
    public static IServiceRegistry AddBoundedContextPostgres<TContext>(
        this IServiceRegistry registry,
        string connectionString,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
        where TContext : class, IBoundedContext
    {
        return registry
            .AddBoundedContext<TContext>()
            .UsePostgres()
            .UseConnection(connectionString)
            .WithLifetime(lifetime)
            .Build();
    }

    /// <summary>
    /// Registers the PostgreSQL provider globally for auto-detection.
    /// </summary>
    public static IServiceRegistry AddPostgresProvider(this IServiceRegistry registry)
    {
        DatabaseProviderRegistry.Register(PostgresProvider.Instance);
        return registry;
    }
}
