using System.Buffers.Binary;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>
/// Creates and drops the model's tables (spec §3.9): one transaction of its own on one rented connection, its first
/// statement the provider's advisory lock on a key of the model's tables, so two ensure operations on one model run one
/// after the other; a transient failure replays the whole operation under the context's retries. With
/// <c>ManageDatabase</c> it also creates or drops the database itself, alone on a connection of the maintenance
/// database, outside any transaction.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class SchemaManager(DbContext context)
{
    /// <summary>
    /// Creates the model's tables when none exists; with <c>ManageDatabase</c>, first the database when it is absent.
    /// </summary>
    /// <returns>True when the database or the tables were created; false when everything already existed.</returns>
    /// <exception cref="InvalidOperationException">
    /// The context has a transaction, the database or the model's tables cannot be created, or only some tables exist.
    /// </exception>
    public async Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken)
    {
        const string operation = nameof(DatabaseFacade.EnsureCreatedAsync);
        RefuseTransaction(operation);
        string? database = ManagedDatabase("EnsureCreatedAsync cannot create the model's tables:");
        RuntimeModel model = context.GetModel();
        DatabaseProvider provider = context.Options.Provider!;
        IReadOnlyList<SqlTable> tables = SchemaOperations.Tables(model);
        // Every DDL check runs here, before any statement.
        string[] ddl =
        [
            .. SchemaOperations
                .Create(model, provider.Mapping.MaxIdentifierBytes, provider.ProductName)
                .Select(provider.Dialect.Generate),
        ];
        if (tables.Count == 0 && database is null)
            return false;
        return await RunAsync(
                operation,
                database,
                async maintenance =>
                {
                    // CREATE DATABASE runs outside any transaction: a database created whose tables then fail stays, and
                    // the next call finds it and creates the tables.
                    bool created =
                        maintenance is not null
                        && await RetriedAsync(
                                token => CreateDatabaseAsync(operation, maintenance, database!, token),
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                    if (tables.Count == 0)
                        return created;
                    bool tablesCreated = await RetriedAsync(
                            token =>
                                AttemptAsync(
                                    operation,
                                    tables,
                                    (connection, existing, names, attemptToken) =>
                                        CreateTablesAsync(connection, existing, names, ddl, attemptToken),
                                    token
                                ),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                    return created || tablesCreated;
                }
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Drops the model's tables, never a schema, in one statement; with <c>ManageDatabase</c>, drops the database instead.
    /// </summary>
    /// <returns>True when the database or any of the tables existed and was dropped; false when none existed.</returns>
    /// <exception cref="InvalidOperationException">The context has a transaction, or the database cannot be named.</exception>
    public async Task<bool> EnsureDeletedAsync(CancellationToken cancellationToken)
    {
        const string operation = nameof(DatabaseFacade.EnsureDeletedAsync);
        RefuseTransaction(operation);
        if (ManagedDatabase("EnsureDeletedAsync cannot drop the database:") is { } database)
        {
            return await RunAsync(
                    operation,
                    database,
                    maintenance =>
                        RetriedAsync(token => DropDatabaseAsync(operation, maintenance!, database, token), cancellationToken)
                )
                .ConfigureAwait(false);
        }
        IReadOnlyList<SqlTable> tables = SchemaOperations.Tables(context.GetModel());
        if (tables.Count == 0)
            return false;
        string drop = context.Options.Provider!.Dialect.Generate(new DropTableOperation(tables));
        return await RunAsync(
                operation,
                null,
                _ =>
                    RetriedAsync(
                        token =>
                            AttemptAsync(
                                operation,
                                tables,
                                async (connection, existing, _, attemptToken) =>
                                {
                                    if (existing.Count == 0)
                                        return false;
                                    await connection.CreateCommand(drop).ExecuteAsync(attemptToken).ConfigureAwait(false);
                                    return true;
                                },
                                token
                            ),
                        cancellationToken
                    )
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The advisory lock key of a set of tables: their quoted names sorted ordinally and joined by a line feed, the first
    /// 8 bytes of the text's SHA-256 read big-endian. The order the tables are given in does not change it.
    /// </summary>
    public static long LockKey(IEnumerable<SqlTable> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        string[] names =
        [
            .. tables.Select(table =>
                table.Schema is null ? Quoted(table.Name) : Quoted(table.Schema) + "." + Quoted(table.Name)
            ),
        ];
        Array.Sort(names, StringComparer.Ordinal);
        return Key(string.Join('\n', names));
    }

    /// <summary>
    /// The advisory lock key of a schema: the text <c>"schema".*</c>, which no set of quoted table names equals, hashed
    /// as <see cref="LockKey"/> hashes.
    /// </summary>
    public static long SchemaLockKey(string schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        return Key(Quoted(schema) + ".*");
    }

    private static long Key(string text) => BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // Standard SQL quoting, the same in every process whatever the provider, so a key depends on the names alone.
    private static string Quoted(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private void RefuseTransaction(string operation)
    {
        if (context.Connection.Transaction is not null)
        {
            throw new InvalidOperationException(
                $"{operation} cannot run inside a transaction: commit or roll back the context's transaction first."
            );
        }
    }

    // The database of ManageDatabase, checked before any I/O; null in tables mode.
    private string? ManagedDatabase(string refusal)
    {
        if (context.Options.MaintenanceDatabase is null)
            return null;
        DatabaseProvider provider = context.Options.Provider!;
        if (provider.Schema.DatabaseName is not { Length: > 0 } database)
            throw new InvalidOperationException("ManageDatabase needs a connection string that names a database.");
        int bytes = IdentifierNames.ByteLength(database);
        int limit = provider.Mapping.MaxIdentifierBytes;
        if (bytes > limit)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{refusal}\nthe database name {database} is {bytes} bytes, over {provider.ProductName}'s {limit}."
                )
            );
        }
        return database;
    }

    private async Task<bool> CreateDatabaseAsync(
        string operation,
        DatabaseSource maintenance,
        string database,
        CancellationToken cancellationToken
    )
    {
        DatabaseProvider provider = context.Options.Provider!;
        string create = provider.Dialect.Generate(new CreateDatabaseOperation(database));
        return await OnMaintenanceAsync(
                operation,
                maintenance,
                async (connection, phase, token) =>
                {
                    if (await DatabaseExistsAsync(connection, provider.Schema, database, token).ConfigureAwait(false))
                        return false;
                    phase.Value = SavePhase.LoneStatementWritten;
                    try
                    {
                        await connection.CreateCommand(create).ExecuteAsync(token).ConfigureAwait(false);
                        return true;
                    }
                    catch (DatabaseException error) when (provider.Schema.IsAlreadyExists(error))
                    {
                        // A concurrent creator got there first: the database is present.
                        return false;
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    private async Task<bool> DropDatabaseAsync(
        string operation,
        DatabaseSource maintenance,
        string database,
        CancellationToken cancellationToken
    )
    {
        DatabaseProvider provider = context.Options.Provider!;
        string drop = provider.Dialect.Generate(new DropDatabaseOperation(database));
        return await OnMaintenanceAsync(
                operation,
                maintenance,
                async (connection, phase, token) =>
                {
                    if (!await DatabaseExistsAsync(connection, provider.Schema, database, token).ConfigureAwait(false))
                        return false;
                    // The server refuses to drop a database any session is connected to, the context's idle ones included.
                    provider.Schema.ClearIdle();
                    phase.Value = SavePhase.LoneStatementWritten;
                    try
                    {
                        await connection.CreateCommand(drop).ExecuteAsync(token).ConfigureAwait(false);
                        return true;
                    }
                    catch (DatabaseException error) when (provider.Schema.IsMissingDatabase(error))
                    {
                        // A concurrent caller dropped it first.
                        return false;
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // One attempt on a connection of the maintenance source, logged as the context's commands; each statement runs alone,
    // outside any transaction, classified as a lone statement once written and as a read before.
    private async Task<bool> OnMaintenanceAsync(
        string operation,
        DatabaseSource maintenance,
        Func<DatabaseConnection, PhaseHolder, CancellationToken, Task<bool>> work,
        CancellationToken cancellationToken
    )
    {
        var phase = new PhaseHolder();
        try
        {
            ContextLog? log = context.Connection.Log;
            log?.BeginOperation();
            DatabaseConnection opened = await maintenance.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            DatabaseConnection connection = log is null ? opened : log.Wrap(opened);
            await using (connection.ConfigureAwait(false))
            {
                phase.Value = SavePhase.Find;
                return await work(connection, phase, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (DatabaseException error)
        {
            if (context.QueryProvider.Executor.Classify(error, operation, phase.Value) is { } wrapped)
                throw wrapped;
            throw;
        }
    }

    private static async Task<bool> DatabaseExistsAsync(
        DatabaseConnection connection,
        DatabaseSchema schema,
        string database,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand command = connection.CreateCommand(schema.DatabaseExistsStatement);
        command.Parameters.Add(database);
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            bool found = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
            return found;
        }
    }

    private static async Task<bool> CreateTablesAsync(
        DatabaseConnection connection,
        HashSet<string> existing,
        string[] names,
        string[] ddl,
        CancellationToken cancellationToken
    )
    {
        if (existing.Count == names.Length)
            return false;
        if (existing.Count > 0)
        {
            throw new InvalidOperationException(
                "EnsureCreatedAsync found only some of the model's tables. Existing: "
                    + string.Join(", ", names.Where(existing.Contains))
                    + ". Missing: "
                    + string.Join(", ", names.Where(name => !existing.Contains(name)))
                    + ". Drop the existing ones or create the missing ones."
            );
        }
        foreach (string statement in ddl)
            await connection.CreateCommand(statement).ExecuteAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    // The detector around the whole operation, and in database mode the maintenance source, used for it alone.
    private async Task<bool> RunAsync(string operation, string? database, Func<DatabaseSource?, Task<bool>> body)
    {
        // The maintenance source bypasses RentAsync, so the open-stream refusal is made here for both modes.
        context.Hold.ThrowIfHeld(operation);
        ConcurrencyDetector.Scope scope = context.StateManager.EnterAsyncOperation(operation);
        try
        {
            if (database is null)
                return await body(null).ConfigureAwait(false);
            DatabaseSource maintenance = context.Options.Provider!.Schema.CreateMaintenanceSource(
                context.Options.MaintenanceDatabase!
            );
            await using (maintenance.ConfigureAwait(false))
                return await body(maintenance).ConfigureAwait(false);
        }
        finally
        {
            scope.Dispose();
            await context.LeaveAsync().ConfigureAwait(false);
        }
    }

    // A transient failure runs the attempt again, whole, under the context's retries.
    private Task<bool> RetriedAsync(Func<CancellationToken, Task<bool>> attempt, CancellationToken cancellationToken) =>
        context.OperationRetries is { } retrying
            ? retrying.RetryOperationAsync(attempt, cancellationToken)
            : attempt(cancellationToken);

    // One attempt: the lock, the existence query and the work in one transaction, classified as a save's transaction.
    private async Task<bool> AttemptAsync(
        string operation,
        IReadOnlyList<SqlTable> tables,
        Func<DatabaseConnection, HashSet<string>, string[], CancellationToken, Task<bool>> work,
        CancellationToken cancellationToken
    )
    {
        DatabaseProvider provider = context.Options.Provider!;
        DatabaseSchema schema = provider.Schema;
        string[] names = [.. tables.Select(provider.Dialect.Table)];
        SavePhase phase = SavePhase.Renting;
        try
        {
            DatabaseConnection connection = await context
                .Connection.RentAsync(operation, cancellationToken)
                .ConfigureAwait(false);
            phase = SavePhase.BeforeCommit;
            try
            {
                DatabaseTransaction transaction = await connection
                    .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
                    .ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    bool result;
                    try
                    {
                        // Models with different tables can share a schema and race on CREATE SCHEMA IF NOT EXISTS
                        // (23505), so each named schema is locked too; schemas in ordinal order, then the tables, is
                        // one order for every caller, so the locks cannot deadlock.
                        foreach (string named in Schemas(tables))
                            await LockAsync(connection, schema, SchemaLockKey(named), cancellationToken).ConfigureAwait(false);
                        await LockAsync(connection, schema, LockKey(tables), cancellationToken).ConfigureAwait(false);
                        HashSet<string> existing = await ExistingAsync(connection, schema, names, cancellationToken)
                            .ConfigureAwait(false);
                        result = await work(connection, existing, names, cancellationToken).ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    catch
                    {
                        await SaveExecutor.RollBackQuietlyAsync(transaction).ConfigureAwait(false);
                        throw;
                    }
                    phase = SavePhase.CommitAnswered;
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return result;
                }
            }
            finally
            {
                await context.Connection.ReturnAsync().ConfigureAwait(false);
            }
        }
        catch (DatabaseException error)
        {
            // A COMMIT that failed without an answer may have committed; one the server answered did not.
            if (phase == SavePhase.CommitAnswered && error.OutcomeUnknown)
                phase = SavePhase.CommitWritten;
            if (context.QueryProvider.Executor.Classify(error, operation, phase) is { } wrapped)
                throw wrapped;
            throw;
        }
    }

    private static IEnumerable<string> Schemas(IReadOnlyList<SqlTable> tables) =>
        tables.Select(table => table.Schema).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    private static async Task LockAsync(
        DatabaseConnection connection,
        DatabaseSchema schema,
        long key,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand command = connection.CreateCommand(schema.LockStatement);
        command.Parameters.Add(key);
        await command.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    // The names of the existence query's answer: those of the given names whose table exists.
    private static async Task<HashSet<string>> ExistingAsync(
        DatabaseConnection connection,
        DatabaseSchema schema,
        string[] names,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand command = connection.CreateCommand(schema.ExistingTablesStatement);
        command.Parameters.AddArray<string>(names);
        HashSet<string> existing = new(StringComparer.Ordinal);
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                existing.Add(reader.GetString(0));
        }
        return existing;
    }

    private sealed class PhaseHolder
    {
        public SavePhase Value { get; set; } = SavePhase.Renting;
    }
}
