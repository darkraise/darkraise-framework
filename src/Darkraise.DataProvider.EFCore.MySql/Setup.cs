using System.Data.Common;
using Darkraise.DataProvider.EFCore.Providers;
using Darkraise.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;

namespace Darkraise.DataProvider.EFCore.MySql;

/// <summary>
/// MySQL database provider implementation.
/// </summary>
public sealed class MySqlProvider : IDatabaseProvider
{
    /// <summary>
    /// Gets the singleton instance of the MySQL provider.
    /// </summary>
    public static MySqlProvider Instance { get; } = new();

    private MySqlProvider() { }

    /// <inheritdoc />
    public string Name => "MySql";

    /// <inheritdoc />
    public void Configure(DbContextOptionsBuilder builder, string connectionString)
    {
        builder.UseMySQL(connectionString);
    }

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString)
    {
        return new MySqlConnection(connectionString);
    }
}

/// <summary>
/// Extension methods for configuring MySQL with BoundedContext.
/// </summary>
public static class Setup
{
    /// <summary>
    /// Configures the builder to use MySQL.
    /// </summary>
    public static BoundedContextBuilder<TContext> UseMySql<TContext>(this BoundedContextBuilder<TContext> builder)
        where TContext : class, IBoundedContext
    {
        return builder.UseProvider(MySqlProvider.Instance);
    }

    /// <summary>
    /// Adds a bounded context using MySQL with the specified connection string.
    /// </summary>
    public static IServiceRegistry AddBoundedContextMySql<TContext>(
        this IServiceRegistry registry,
        string connectionString,
        ServiceLifetime lifetime = ServiceLifetime.Scoped)
        where TContext : class, IBoundedContext
    {
        return registry
            .AddBoundedContext<TContext>()
            .UseMySql()
            .UseConnection(connectionString)
            .WithLifetime(lifetime)
            .Build();
    }

    /// <summary>
    /// Registers the MySQL provider globally for auto-detection.
    /// </summary>
    public static IServiceRegistry AddMySqlProvider(this IServiceRegistry registry)
    {
        DatabaseProviderRegistry.Register(MySqlProvider.Instance);
        return registry;
    }
}
