using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.MySql;

/// <summary>
/// MySQL's part of the ensure operations over one source: DDL commits implicitly, so the operations run without a
/// transaction under server-wide named locks (<c>GET_LOCK</c>).
/// </summary>
/// <param name="source">The context's source.</param>
/// <param name="settings">The provider's server settings, read on the first rent; null until then.</param>
[Experimental("DRDATA001")]
internal sealed class MySqlSchema(MySqlSource source, Func<MySqlServerSettings?> settings) : DatabaseSchema
{
    /// <summary>Every schema lock's name starts with it.</summary>
    internal const string LockPrefix = "darkraise_schema_";

    /// <summary>MySQL's limit on a lock name, in characters.</summary>
    internal const int MaxLockName = 64;

    /// <summary>The tables of the schemas named by its parameters, one per schema.</summary>
    internal const string ExistingTables =
        "SELECT TABLE_SCHEMA, TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA IN (";

    /// <summary>ER_DB_CREATE_EXISTS.</summary>
    private const int DatabaseExistsError = 1007;

    /// <summary>ER_BAD_DB_ERROR.</summary>
    private const int UnknownDatabaseError = 1049;

    /// <summary>A row when the database exists.</summary>
    internal const string DatabaseExists = "SELECT 1 FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = ?";

    /// <inheritdoc/>
    public override bool TransactionalDdl => false;

    /// <inheritdoc/>
    /// <remarks>The name is a prefix and hexadecimal digits (<see cref="LockName"/>), so it needs no escaping.</remarks>
    public override string AcquireLock(string name, int waitSeconds)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Create(CultureInfo.InvariantCulture, $"SELECT GET_LOCK('{name}', {waitSeconds})");
    }

    /// <inheritdoc/>
    public override string ReleaseLocks => "SELECT RELEASE_ALL_LOCKS()";

    /// <inheritdoc/>
    /// <remarks>A broken connection is closed when it is returned, which ends its session and its locks.</remarks>
    public override void LocksNotReleased(DatabaseConnection connection) =>
        MySqlConnection.Of(connection)?.Break("the schema locks could not be released");

    /// <inheritdoc/>
    public override string CurrentDatabaseStatement => "SELECT DATABASE()";

    /// <inheritdoc/>
    /// <remarks>
    /// <see cref="LockPrefix"/> and the first 47 hexadecimal digits of the SHA-256 of the key and the database, 64
    /// characters in all.
    /// </remarks>
    public override string LockName(long key, string? database)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{key}\n{database}")));
        return LockPrefix + Convert.ToHexStringLower(hash)[..(MaxLockName - LockPrefix.Length)];
    }

    /// <inheritdoc/>
    public override int LockWaitSeconds => LockWait(source.Options.DefaultCommandTimeout);

    /// <inheritdoc/>
    /// <remarks>
    /// <paramref name="serverSettings"/> is a <see cref="MySqlServerSettings"/>: at <c>lower_case_table_names</c> 0 the
    /// server compares names as written; at 1 and 2 it compares them case-insensitively. Ordinal when none was read.
    /// </remarks>
    public override StringComparer TableNameComparer(object? serverSettings) =>
        serverSettings is MySqlServerSettings { LowerCaseTableNames: not 0 }
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    /// <inheritdoc/>
    /// <remarks>The text up to its schema list: <see cref="ExistingTablesAsync"/> closes it.</remarks>
    public override string ExistingTablesStatement => ExistingTables;

    /// <inheritdoc/>
    /// <remarks>
    /// One query over the schemas the tables name, <paramref name="database"/> for the unqualified ones; a name matches
    /// by <see cref="TableNameComparer"/>. Unqualified tables of a connection with no database exist nowhere.
    /// </remarks>
    public override async Task<HashSet<string>> ExistingTablesAsync(
        DatabaseConnection connection,
        IReadOnlyList<SqlTable> tables,
        string[] names,
        string? database,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(names);
        StringComparer comparer = TableNameComparer(settings());
        string?[] schemas = [.. tables.Select(table => table.Schema ?? database)];
        string[] distinct = [.. schemas.OfType<string>().Distinct(comparer)];
        HashSet<string> existing = new(StringComparer.Ordinal);
        if (distinct.Length == 0)
            return existing;
        DatabaseCommand command = connection.CreateCommand(ExistingTables + string.Join(", ", distinct.Select(_ => "?")) + ")");
        foreach (string schema in distinct)
            command.Parameters.Add(schema);
        var found = new List<(string Schema, string Name)>();
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                found.Add((reader.GetString(0), reader.GetString(1)));
        }
        for (int i = 0; i < tables.Count; i++)
        {
            if (
                schemas[i] is { } schema
                && found.Exists(row => comparer.Equals(row.Schema, schema) && comparer.Equals(row.Name, tables[i].Name))
            )
            {
                existing.Add(names[i]);
            }
        }
        return existing;
    }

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
}
