using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.SqlServer;

/// <summary>SQL Server's part of the ensure operations over one source.</summary>
[Experimental("DRDATA001")]
internal sealed class SqlServerSchema(SqlServerSource source) : TransactionalSchema
{
    private const string Master = "master";

    private const int DatabaseExistsError = 1801;
    private const int DropOfMissingError = 3701;
    private const int UnknownDatabaseError = 911;

    /// <summary>The application lock held until the transaction ends; a refusal, which the procedure only returns, is raised.</summary>
    internal const string Lock =
        "DECLARE @resource nvarchar(255) = N'darkraise_schema_' + CAST(@p0 AS nvarchar(20)), @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', "
        + "@LockTimeout = -1; "
        + "IF @result < 0 THROW 50000, N'The lock on the schema was not granted.', 1;";

    /// <summary>
    /// The application lock on a database's name, held in <c>master</c> until its session ends: a second creator waits
    /// instead of connecting to a database whose settings are still being changed, which would end its session.
    /// </summary>
    internal const string DatabaseLock =
        "DECLARE @resource nvarchar(255) = N'darkraise_database_' + LOWER(@p0), @result int; "
        + "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Session', "
        + "@LockTimeout = -1; "
        + "IF @result < 0 THROW 50000, N'The lock on the database was not granted.', 1;";

    /// <summary>The existing tables among the names, each resolved as a query would resolve it.</summary>
    internal const string ExistingTables = "SELECT n FROM (VALUES {0}) AS v(n) WHERE OBJECT_ID(n, N'U') IS NOT NULL";

    /// <summary>A row when the database exists.</summary>
    internal const string DatabaseExists = "SELECT 1 WHERE DB_ID(@p0) IS NOT NULL";

    /// <inheritdoc/>
    public override string LockStatement => Lock;

    /// <inheritdoc/>
    /// <remarks>A format over the names' parameters, which <see cref="ExistingTablesAsync"/> writes.</remarks>
    public override string ExistingTablesStatement => ExistingTables;

    /// <inheritdoc/>
    public override async Task<HashSet<string>> ExistingTablesAsync(
        DatabaseConnection connection,
        IReadOnlyList<SqlTable> tables,
        string[] names,
        string? database,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(names);
        HashSet<string> existing = new(StringComparer.Ordinal);
        SqlDialect dialect = SqlServerSqlDialect.Instance;
        foreach (string[] chunk in names.Chunk(dialect.MaxPlaceholders))
        {
            string rows = string.Join(", ", chunk.Select((_, i) => "(" + dialect.Placeholder(i + 1) + ")"));
            DatabaseCommand command = connection.CreateCommand(ExistingTables.Replace("{0}", rows, StringComparison.Ordinal));
            foreach (string name in chunk)
                command.Parameters.Add(name);
            RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    existing.Add(reader.GetString(0));
            }
        }

        return existing;
    }

    /// <inheritdoc/>
    public override string? DatabaseLockStatement => DatabaseLock;

    /// <inheritdoc/>
    public override string DatabaseExistsStatement => DatabaseExists;

    /// <inheritdoc/>
    public override string? DatabaseName => source.Options.InitialCatalog;

    /// <inheritdoc/>
    /// <remarks>Not pooled, so a closed connection ends its session and with it <see cref="DatabaseLock"/>.</remarks>
    public override DatabaseSource CreateMaintenanceSource(string maintenanceDatabase)
    {
        ArgumentNullException.ThrowIfNull(maintenanceDatabase);
        SqlServerSourceOptions options = source.Options.Snapshot();
        options.InitialCatalog = maintenanceDatabase.Length == 0 ? Master : maintenanceDatabase;
        options.Pooling = false;
        return new SqlServerSource(options);
    }

    /// <inheritdoc/>
    public override bool IsAlreadyExists(DatabaseException error) =>
        error is DatabaseServerException { ErrorNumber: DatabaseExistsError };

    /// <inheritdoc/>
    public override bool IsMissingDatabase(DatabaseException error) =>
        error is DatabaseServerException { ErrorNumber: DropOfMissingError or UnknownDatabaseError };

    /// <inheritdoc/>
    public override void ClearIdle() => source.Pool?.ClearIdle();
}
