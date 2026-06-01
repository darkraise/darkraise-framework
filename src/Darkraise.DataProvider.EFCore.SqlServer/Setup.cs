using System.Data.Common;
using Darkraise.DataProvider.EFCore.Providers;
using Darkraise.DependencyInjection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Darkraise.DataProvider.EFCore.SqlServer;

/// <summary>
/// SQL Server database provider implementation.
/// </summary>
public sealed class SqlServerProvider : IDatabaseProvider
{
    /// <summary>
    /// Gets the singleton instance of the SQL Server provider.
    /// </summary>
    public static SqlServerProvider Instance { get; } = new();

    private SqlServerProvider() { }

    /// <inheritdoc />
    public string Name => "SqlServer";

    /// <inheritdoc />
    public void Configure(DbContextOptionsBuilder builder, string connectionString)
    {
        builder.UseSqlServer(connectionString);
    }

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString)
    {
        return new SqlConnection(connectionString);
    }
}

/// <summary>
/// Extension methods for configuring SQL Server with BoundedContext.
/// </summary>
public static class Setup
{
    /// <summary>
    /// Configures the builder to use SQL Server.
    /// </summary>
    public static BoundedContextBuilder<TContext> UseSqlServer<TContext>(this BoundedContextBuilder<TContext> builder)
        where TContext : class, IBoundedContext
    {
        return builder.UseProvider(SqlServerProvider.Instance);
    }

    /// <summary>
    /// Adds a bounded context using SQL Server with the specified connection string.
    /// </summary>
    public static IServiceRegistry AddBoundedContextSqlServer<TContext>(
        this IServiceRegistry registry,
        string connectionString,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
        where TContext : class, IBoundedContext
    {
        return registry
            .AddBoundedContext<TContext>()
            .UseSqlServer()
            .UseConnection(connectionString)
            .WithLifetime(lifetime)
            .Build();
    }

    /// <summary>
    /// Registers the SQL Server provider globally for auto-detection.
    /// </summary>
    public static IServiceRegistry AddSqlServerProvider(this IServiceRegistry registry)
    {
        DatabaseProviderRegistry.Register(SqlServerProvider.Instance);
        return registry;
    }
}
