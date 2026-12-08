using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data;

/// <summary>PostgreSQL settings of a context's options, given to <c>UsePostgres</c>.</summary>
[Experimental("DRDATA001")]
public sealed class PostgresContextOptionsBuilder
{
    internal PostgresContextOptionsBuilder() { }

    internal string? MaintenanceDatabase { get; private set; }

    internal bool ChainedSaves { get; private set; } = true;

    internal QuerySplittingBehavior? QuerySplitting { get; private set; }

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

    /// <summary>
    /// Sets whether a save sends the inserts and foreign-key updates that a key generated in the same save connects as
    /// one statement per chain (the default), or as a round trip per dependency level, the path other providers take.
    /// </summary>
    /// <param name="enabled">True to chain such statements; false for a round trip per level.</param>
    /// <returns>This builder.</returns>
    public PostgresContextOptionsBuilder UseChainedSaves(bool enabled = true)
    {
        ChainedSaves = enabled;
        return this;
    }

    /// <summary>
    /// Sets how a query that writes neither <c>AsSplitQuery</c> nor <c>AsSingleQuery</c> loads its collection includes.
    /// Once set, a query of several sibling collections logs no Warning of the rows they multiply.
    /// </summary>
    /// <param name="behavior">One statement, or a statement per collection include.</param>
    /// <returns>This builder.</returns>
    public PostgresContextOptionsBuilder UseQuerySplittingBehavior(QuerySplittingBehavior behavior)
    {
        QuerySplitting = behavior;
        return this;
    }
}
