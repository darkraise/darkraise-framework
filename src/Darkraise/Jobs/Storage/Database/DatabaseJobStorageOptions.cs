using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Jobs.Storage.Database;

/// <summary>
/// The table names of the database job store and whether it creates its tables. The store copies the options when it
/// is built, so a later change to an instance does not reach it.
/// </summary>
[Experimental("DRDATA001")]
public sealed class DatabaseJobStorageOptions
{
    /// <summary>
    /// The text put before the three table names <c>Jobs</c>, <c>RecurringJobs</c> and <c>JobHistory</c>; empty by
    /// default, and null is the empty prefix. <c>Darkraise.Jobs.EFCore</c> uses the same default names with other
    /// columns, so a database that holds its tables needs a prefix or a <see cref="Schema"/> for this store.
    /// </summary>
    public string TablePrefix { get; set; } = "";

    /// <summary>
    /// The schema of the three tables; null by default, which leaves the names unqualified, and an empty string is no
    /// schema. Table creation creates a named schema that is missing.
    /// </summary>
    public string? Schema { get; set; }

    /// <summary>
    /// Whether the store creates its tables when they are missing; false by default. The creation runs on the store's
    /// first operation, once per store, not when the store is registered or built; a failed creation is tried again by
    /// the next operation. When false, the host creates the tables with <c>DatabaseJobStorage.EnsureCreatedAsync</c> or
    /// its own script, and an operation on a database without them throws. Either way the store's first operation
    /// refuses tables of these names that lack its claim columns.
    /// </summary>
    public bool AutoCreateTables { get; set; }
}
