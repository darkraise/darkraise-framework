using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Providers.MySql;

/// <summary>MySQL's part of the ensure operations over one source.</summary>
[Experimental("DRDATA001")]
internal sealed class MySqlSchema(MySqlSource source) : DatabaseSchema
{
    /// <summary>ER_DB_CREATE_EXISTS.</summary>
    private const int DatabaseExistsError = 1007;

    /// <summary>ER_BAD_DB_ERROR.</summary>
    private const int UnknownDatabaseError = 1049;

    /// <summary>A row when the database exists.</summary>
    internal const string DatabaseExists = "SELECT 1 FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = ?";

    /// <inheritdoc/>
    public override string LockStatement => throw Unsupported();

    /// <inheritdoc/>
    public override string ExistingTablesStatement => throw Unsupported();

    /// <inheritdoc/>
    public override string DatabaseExistsStatement => DatabaseExists;

    /// <inheritdoc/>
    public override string? DatabaseName => source.Options.Database;

    /// <inheritdoc/>
    /// <remarks>MySQL needs no maintenance database: an empty name connects with no database selected.</remarks>
    public override DatabaseSource CreateMaintenanceSource(string maintenanceDatabase)
    {
        ArgumentNullException.ThrowIfNull(maintenanceDatabase);
        MySqlSourceOptions options = source.Options.Snapshot();
        options.Database = maintenanceDatabase.Length == 0 ? null : maintenanceDatabase;
        return new MySqlSource(options);
    }

    /// <inheritdoc/>
    public override bool IsAlreadyExists(DatabaseException error) =>
        error is DatabaseServerException { ErrorNumber: DatabaseExistsError };

    /// <inheritdoc/>
    public override bool IsMissingDatabase(DatabaseException error) =>
        error is DatabaseServerException { ErrorNumber: UnknownDatabaseError };

    /// <inheritdoc/>
    public override void ClearIdle() => source.Pool?.ClearIdle();

    private static NotSupportedException Unsupported() => new("The MySQL provider does not create schemas yet.");
}
