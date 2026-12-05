using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>PostgreSQL settings of a context's options, given to <c>UsePostgres</c>.</summary>
[Experimental("DRDATA001")]
public sealed class PostgresContextOptionsBuilder
{
    internal PostgresContextOptionsBuilder() { }

    internal string? MaintenanceDatabase { get; private set; }

    /// <summary>
    /// Lets <c>EnsureCreatedAsync</c> create the connection string's database when it is missing, and
    /// <c>EnsureDeletedAsync</c> drop it, through a connection to <paramref name="maintenanceDatabase"/>.
    /// </summary>
    /// <param name="maintenanceDatabase">The database connected to while the context's own is created or dropped.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="maintenanceDatabase"/> is null.</exception>
    public PostgresContextOptionsBuilder ManageDatabase(string maintenanceDatabase = "postgres")
    {
        ArgumentNullException.ThrowIfNull(maintenanceDatabase);
        MaintenanceDatabase = maintenanceDatabase;
        return this;
    }
}
