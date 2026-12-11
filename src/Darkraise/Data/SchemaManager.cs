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
/// after the other; a transient failure replays the whole operation under the context's retries. Where DDL is not
/// transactional (MySQL), the same locks are session locks taken in the same order and released at the end, and the
/// statements run without a transaction. With <c>ManageDatabase</c> it also creates or drops the database itself, alone
/// on a connection of the maintenance database, outside any transaction.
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
        string[] ddl = [.. SchemaOperations.Create(model, provider.Mapping).Select(provider.Dialect.Generate)];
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

    /// <summary>
    /// The lock keys of an ensure operation on <paramref name="tables"/>, in the order they are taken: one per named
    /// schema in ordinal order, then the tables'. Models with different tables can share a schema and race on its
    /// creation, so each schema is locked too; one order for every caller means the locks cannot deadlock.
    /// </summary>
    public static IReadOnlyList<long> LockKeys(IReadOnlyList<SqlTable> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        return [.. Schemas(tables).Select(SchemaLockKey), LockKey(tables)];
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
        DatabaseProvider provider = context.Options.Provider!;
        if (!provider.ManagesDatabase)
            return null;
        if (provider.Schema.DatabaseName is not { Length: > 0 } database)
            throw new InvalidOperationException("ManageDatabase needs a connection string that names a database.");
        int length = provider.Mapping.IdentifierLength(database);
        if (length > provider.Mapping.MaxIdentifierLength)
        {
            throw new InvalidOperationException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{refusal}\nthe database name {database} is {length} {provider.Mapping.IdentifierUnit}, over {provider.Mapping.IdentifierLimitText}."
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
            // A provider that manages databases without a maintenance database connects naming none.
            DatabaseProvider provider = context.Options.Provider!;
            DatabaseSource maintenance = provider.Schema.CreateMaintenanceSource(provider.MaintenanceDatabase ?? "");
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

    // One attempt: the locks, the existence query and the work, in one transaction where DDL is transactional.
    private Task<bool> AttemptAsync(
        string operation,
        IReadOnlyList<SqlTable> tables,
        Func<DatabaseConnection, HashSet<string>, string[], CancellationToken, Task<bool>> work,
        CancellationToken cancellationToken
    ) =>
        context.Options.Provider!.Schema.TransactionalDdl
            ? TransactionalAttemptAsync(operation, tables, work, cancellationToken)
            : SessionLockedAttemptAsync(operation, tables, work, cancellationToken);

    private async Task<bool> TransactionalAttemptAsync(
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
                        foreach (long key in LockKeys(tables))
                            await LockAsync(connection, schema, key, cancellationToken).ConfigureAwait(false);
                        HashSet<string> existing = await schema
                            .ExistingTablesAsync(connection, tables, names, null, cancellationToken)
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

    // DDL commits implicitly, so there is no transaction: the session locks keep two operations on one model apart, and
    // every statement after the reads is classified as a lone statement written.
    private async Task<bool> SessionLockedAttemptAsync(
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
            try
            {
                phase = SavePhase.Find;
                bool locked = false;
                try
                {
                    string? database = await ReadStringAsync(connection, schema.CurrentDatabaseStatement, cancellationToken)
                        .ConfigureAwait(false);
                    foreach (long key in LockKeys(tables))
                    {
                        locked = true;
                        await AcquireAsync(operation, connection, schema, schema.LockName(key, database), cancellationToken)
                            .ConfigureAwait(false);
                    }
                    HashSet<string> existing = await schema
                        .ExistingTablesAsync(connection, tables, names, database, cancellationToken)
                        .ConfigureAwait(false);
                    phase = SavePhase.LoneStatementWritten;
                    return await work(connection, existing, names, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    if (locked)
                        await ReleaseQuietlyAsync(connection, schema).ConfigureAwait(false);
                }
            }
            finally
            {
                await context.Connection.ReturnAsync().ConfigureAwait(false);
            }
        }
        catch (DatabaseException error)
        {
            if (context.QueryProvider.Executor.Classify(error, operation, phase) is { } wrapped)
                throw wrapped;
            throw;
        }
    }

    private static async Task AcquireAsync(
        string operation,
        DatabaseConnection connection,
        DatabaseSchema schema,
        string name,
        CancellationToken cancellationToken
    )
    {
        int wait = schema.LockWaitSeconds;
        DatabaseCommand command = connection.CreateCommand(schema.AcquireLock(name, wait));
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        long? answer = null;
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                answer ??= reader.IsNull(0) ? null : reader.GetInt64(0);
        }
        // 0: the wait ran out; NULL: the server gave up on the lock (an error, or the session was killed).
        if (answer != 1)
        {
            throw new DatabaseTimeoutException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{operation} could not take the schema lock {name} within {wait} s: another session holds it. No DDL ran."
                )
            );
        }
    }

    // The session's end, or the pool's reset before the connection's next rent, releases the locks too, so a failed
    // release loses nothing and must not hide the operation's own outcome or exception.
    private static async Task ReleaseQuietlyAsync(DatabaseConnection connection, DatabaseSchema schema)
    {
        try
        {
            await connection.CreateCommand(schema.ReleaseLocks).ExecuteAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (DatabaseException) { }
    }

    private static async Task<string?> ReadStringAsync(
        DatabaseConnection connection,
        string statement,
        CancellationToken cancellationToken
    )
    {
        RowReader reader = await connection.CreateCommand(statement).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        string? value = null;
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                value ??= reader.IsNull(0) ? null : reader.GetString(0);
        }
        return value;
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

    private sealed class PhaseHolder
    {
        public SavePhase Value { get; set; } = SavePhase.Renting;
    }
}
