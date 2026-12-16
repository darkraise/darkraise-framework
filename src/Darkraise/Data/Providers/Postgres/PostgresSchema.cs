using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Providers.Postgres;

/// <summary>PostgreSQL's part of the ensure operations over one source.</summary>
[Experimental("DRDATA001")]
internal sealed class PostgresSchema(PostgresSource source) : TransactionalSchema
{
    /// <summary>The advisory lock held until the transaction ends.</summary>
    internal const string Lock = "SELECT pg_advisory_xact_lock($1)";

    /// <summary>The existing tables among the names, each resolved as a query would resolve it.</summary>
    internal const string ExistingTables = "SELECT n FROM unnest($1::text[]) AS n WHERE to_regclass(n) IS NOT NULL";

    /// <summary>A row when the database exists.</summary>
    internal const string DatabaseExists = "SELECT 1 FROM pg_database WHERE datname = $1";

    /// <inheritdoc/>
    public override string LockStatement => Lock;

    /// <inheritdoc/>
    public override string ExistingTablesStatement => ExistingTables;

    /// <inheritdoc/>
    public override string DatabaseExistsStatement => DatabaseExists;

    /// <inheritdoc/>
    public override string? DatabaseName => source.Options.Database;

    /// <inheritdoc/>
    public override DatabaseSource CreateMaintenanceSource(string maintenanceDatabase)
    {
        ArgumentNullException.ThrowIfNull(maintenanceDatabase);
        PostgresSourceOptions options = source.Options.Snapshot();
        options.Database = maintenanceDatabase;
        return new PostgresSource(options);
    }

    /// <inheritdoc/>
    public override bool IsAlreadyExists(DatabaseException error) => AlreadyExists(error);

    /// <inheritdoc/>
    public override bool IsMissingDatabase(DatabaseException error) => MissingDatabase(error);

    /// <inheritdoc/>
    public override void ClearIdle() => source.Pool?.ClearIdle();

    /// <summary>
    /// 42P04 (duplicate_database), or 23505 on <c>pg_database_datname_index</c>: the loser of two concurrent creates
    /// passes the server's own existence check and then fails on the catalog's unique index.
    /// </summary>
    internal static bool AlreadyExists(DatabaseException error) =>
        error
            is DatabaseServerException { SqlState: "42P04" }
                or DatabaseServerException { SqlState: "23505", ConstraintName: "pg_database_datname_index" };

    /// <summary>3D000 (invalid_catalog_name).</summary>
    internal static bool MissingDatabase(DatabaseException error) => error is DatabaseServerException { SqlState: "3D000" };
}
