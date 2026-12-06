using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Providers;

/// <summary>
/// The provider's part of the ensure operations (spec §3.9): its lock, existence and database statements, the SQLSTATEs
/// they tolerate, the maintenance source and the clearing of idle pooled connections.
/// </summary>
[Experimental("DRDATA001")]
internal abstract class DatabaseSchema
{
    /// <summary>Takes a transaction-scoped lock on one 64-bit key, its only parameter.</summary>
    public abstract string LockStatement { get; }

    /// <summary>
    /// Returns which of the tables exist, from one parameter: their quoted, optionally schema-qualified names as an array.
    /// </summary>
    public abstract string ExistingTablesStatement { get; }

    /// <summary>Returns a row when the database named by its only parameter exists.</summary>
    public abstract string DatabaseExistsStatement { get; }

    /// <summary>The database the context's source connects to; null when its options name none.</summary>
    public abstract string? DatabaseName { get; }

    /// <summary>A new source with the context source's options, connecting to <paramref name="maintenanceDatabase"/>.</summary>
    /// <remarks>The caller disposes it.</remarks>
    public abstract DatabaseSource CreateMaintenanceSource(string maintenanceDatabase);

    /// <summary>Whether a database create failed because the database already exists, a concurrent create included.</summary>
    public abstract bool IsAlreadyExists(DatabaseException error);

    /// <summary>Whether a statement failed because its database does not exist.</summary>
    public abstract bool IsMissingDatabase(DatabaseException error);

    /// <summary>Closes every idle pooled connection of the context's source, whatever the pool's minimum size.</summary>
    public abstract void ClearIdle();
}
