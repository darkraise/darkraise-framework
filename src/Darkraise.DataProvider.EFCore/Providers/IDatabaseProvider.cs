using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Darkraise.DataProvider.EFCore.Providers;

/// <summary>
/// Abstraction for database provider configuration.
/// Implementations handle provider-specific DbContext setup.
/// </summary>
public interface IDatabaseProvider
{
    /// <summary>
    /// Gets the unique identifier for this provider (e.g., "SqlServer", "Postgres", "Sqlite").
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Configures the DbContextOptionsBuilder for this database provider.
    /// </summary>
    /// <param name="builder">The options builder to configure.</param>
    /// <param name="connectionString">The database connection string.</param>
    void Configure(DbContextOptionsBuilder builder, string connectionString);

    /// <summary>
    /// Creates a new database connection for this provider.
    /// </summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>A new database connection.</returns>
    DbConnection CreateConnection(string connectionString);
}
