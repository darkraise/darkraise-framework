using System.Data.Common;
using Darkraise.DataProvider.EFCore.Providers;
using Darkraise.DependencyInjection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Darkraise.DataProvider.EFCore.Sqlite;

/// <summary>
/// SQLite database provider implementation.
/// </summary>
public sealed class SqliteProvider : IDatabaseProvider
{
    /// <summary>
    /// Gets the singleton instance of the SQLite provider.
    /// </summary>
    public static SqliteProvider Instance { get; } = new();

    private SqliteProvider() { }

    /// <inheritdoc />
    public string Name => "Sqlite";

    /// <inheritdoc />
    public void Configure(DbContextOptionsBuilder builder, string connectionString)
    {
        builder.UseSqlite(connectionString);
    }

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString)
    {
        return new SqliteConnection(connectionString);
    }
}

/// <summary>
/// Extension methods for configuring SQLite with BoundedContext.
/// </summary>
public static class Setup
{
    /// <summary>
    /// Configures the builder to use SQLite.
    /// </summary>
    public static BoundedContextBuilder<TContext> UseSqlite<TContext>(this BoundedContextBuilder<TContext> builder)
        where TContext : class, IBoundedContext
    {
        return builder.UseProvider(SqliteProvider.Instance);
    }

    /// <summary>
    /// Adds a bounded context using SQLite with the specified connection string.
    /// </summary>
    public static IServiceRegistry AddBoundedContextSqlite<TContext>(
        this IServiceRegistry registry,
        string connectionString,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TContext : class, IBoundedContext
    {
        return registry
            .AddBoundedContext<TContext>()
            .UseSqlite()
            .UseConnection(connectionString)
            .WithLifetime(lifetime)
            .Build();
    }

    /// <summary>
    /// Registers the SQLite provider globally for auto-detection.
    /// </summary>
    public static IServiceRegistry AddSqliteProvider(this IServiceRegistry registry)
    {
        DatabaseProviderRegistry.Register(SqliteProvider.Instance);
        return registry;
    }
}
