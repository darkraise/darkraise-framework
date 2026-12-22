using System.Buffers.Binary;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.ExceptionServices;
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
        IReadOnlyList<DdlOperation> operations = SchemaOperations.Create(model, provider.Mapping);
        string[] ddl = [.. operations.Select(provider.Dialect.Generate)];
        SqlTable?[] creates = [.. operations.Select(operation => (operation as CreateTableOperation)?.Table)];
        if (tables.Count == 0 && database is null)
            return false;
        var cleanup = new CleanupOutcome();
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
                                        CreateTablesAsync(
                                            connection,
                                            tables,
                                            existing,
                                            names,
                                            ddl,
                                            creates,
                                            cleanup,
                                            attemptToken
                                        ),
                                    token
                                ),
                            () => cleanup.Failed,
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
        string drop = context.Options.Provider!.Dialect.Generate(SchemaOperations.Drop(context.GetModel()));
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

    /// <summary>
    /// The session lock names of an ensure operation on <paramref name="tables"/>, in <see cref="LockKeys"/>' order. A
    /// schema names the same database from any connection, so only the tables' lock holds <paramref name="database"/>,
    /// and only when some table is unqualified: two hosts whose connections name different default databases then
    /// still share every lock of a fully qualified model.
    /// </summary>
    public static IReadOnlyList<string> SessionLockNames(
        SessionLockedSchema schema,
        IReadOnlyList<SqlTable> tables,
        string? database
    )
    {
        ArgumentNullException.ThrowIfNull(schema);
        IReadOnlyList<long> keys = LockKeys(tables);
        string? tablesDatabase = tables.Any(table => table.Schema is null) ? database : null;
        var names = new string[keys.Count];
        for (int i = 0; i < names.Length; i++)
            names[i] = schema.LockName(keys[i], i == names.Length - 1 ? tablesDatabase : null);
        return names;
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
                database,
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
                database,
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

    // One attempt on a connection of the maintenance source, under the provider's lock on the database where it has one,
    // logged as the context's commands; each statement runs alone, outside any transaction, classified as a lone statement
    // once written and as a read before.
    private async Task<bool> OnMaintenanceAsync(
        string operation,
        DatabaseSource maintenance,
        string database,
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
                if (context.Options.Provider!.Schema.DatabaseLockStatement is { } take)
                {
                    DatabaseCommand command = connection.CreateCommand(take);
                    command.Parameters.Add(database);
                    await command.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                }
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

    private async Task<bool> CreateTablesAsync(
        DatabaseConnection connection,
        IReadOnlyList<SqlTable> tables,
        HashSet<string> existing,
        string[] names,
        string[] ddl,
        SqlTable?[] creates,
        CleanupOutcome cleanup,
        CancellationToken cancellationToken
    )
    {
        if (existing.Count == names.Length)
            return false;
        DatabaseProvider provider = context.Options.Provider!;
        if (existing.Count > 0)
        {
            string message =
                "EnsureCreatedAsync found only some of the model's tables. Existing: "
                + string.Join(", ", names.Where(existing.Contains))
                + ". Missing: "
                + string.Join(", ", names.Where(name => !existing.Contains(name)))
                + ". Drop the existing ones or create the missing ones.";
            if (provider.Schema is SessionLockedSchema)
            {
                // DDL commits implicitly here, so an interrupted EnsureCreatedAsync can leave such a set behind.
                SqlTable[] present = [.. tables.Where((_, i) => existing.Contains(names[i]))];
                message +=
                    " If an interrupted EnsureCreatedAsync left them, drop them with: "
                    + provider.Dialect.Generate(new DropTableOperation(present));
            }
            throw new InvalidOperationException(message);
        }
        if (provider.Schema is TransactionalSchema)
        {
            foreach (string statement in ddl)
                await connection.CreateCommand(statement).ExecuteAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        List<SqlTable> created = [];
        try
        {
            for (int i = 0; i < ddl.Length; i++)
            {
                await connection.CreateCommand(ddl[i]).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                if (creates[i] is { } table)
                    created.Add(table);
            }
        }
        catch (Exception) when (created.Count > 0)
        {
            cleanup.Failed = !await DropCreatedAsync(connection, provider.Dialect, created).ConfigureAwait(false);
            throw;
        }
        return true;
    }

    // Each DDL statement committed on its own, so the tables this call created are dropped, in one statement, before the
    // failure is rethrown; a schema is never dropped. The caller's token may be what failed the call, so the cleanup takes
    // none and is bounded by the command timeout. False when the cleanup failed too: the tables are left and named in a
    // Warning, and the caller still throws its own failure.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Whatever the cleanup throws, the operation's own failure is the exception to throw."
    )]
    private async Task<bool> DropCreatedAsync(DatabaseConnection connection, SqlDialect dialect, List<SqlTable> created)
    {
        string drop = dialect.Generate(new DropTableOperation(created));
        try
        {
            await connection.CreateCommand(drop).ExecuteAsync(CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception error)
        {
            context.Connection.Log?.Warning(
                "EnsureCreatedAsync failed after creating some of the model's tables, and dropping them failed too, so "
                    + "they are left: "
                    + string.Join(", ", created.Select(dialect.Table))
                    + ". The next EnsureCreatedAsync refuses them until they are dropped: "
                    + drop,
                error
            );
            return false;
        }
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

    // As RetriedAsync, except that a failure thrown once final() is true is thrown as it is, never replayed: the attempt
    // hands it to the strategy as a result, which the strategy returns without looking at it.
    private async Task<bool> RetriedAsync(
        Func<CancellationToken, Task<bool>> attempt,
        Func<bool> final,
        CancellationToken cancellationToken
    )
    {
        if (context.OperationRetries is not { } retrying)
            return await attempt(cancellationToken).ConfigureAwait(false);
        (bool result, ExceptionDispatchInfo? failure) = await retrying
            .RetryOperationAsync<(bool, ExceptionDispatchInfo?)>(
                async token =>
                {
                    try
                    {
                        return (await attempt(token).ConfigureAwait(false), null);
                    }
                    catch (Exception error) when (final())
                    {
                        return (false, ExceptionDispatchInfo.Capture(error));
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        failure?.Throw();
        return result;
    }

    // One attempt: the locks, the existence query and the work, in one transaction where DDL is transactional.
    private Task<bool> AttemptAsync(
        string operation,
        IReadOnlyList<SqlTable> tables,
        Func<DatabaseConnection, HashSet<string>, string[], CancellationToken, Task<bool>> work,
        CancellationToken cancellationToken
    ) =>
        context.Options.Provider!.Schema switch
        {
            TransactionalSchema schema => TransactionalAttemptAsync(operation, schema, tables, work, cancellationToken),
            SessionLockedSchema schema => SessionLockedAttemptAsync(operation, schema, tables, work, cancellationToken),
            _ => throw new UnreachableException(),
        };

    private async Task<bool> TransactionalAttemptAsync(
        string operation,
        TransactionalSchema schema,
        IReadOnlyList<SqlTable> tables,
        Func<DatabaseConnection, HashSet<string>, string[], CancellationToken, Task<bool>> work,
        CancellationToken cancellationToken
    )
    {
        DatabaseProvider provider = context.Options.Provider!;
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
        SessionLockedSchema schema,
        IReadOnlyList<SqlTable> tables,
        Func<DatabaseConnection, HashSet<string>, string[], CancellationToken, Task<bool>> work,
        CancellationToken cancellationToken
    )
    {
        DatabaseProvider provider = context.Options.Provider!;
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
                    // Unqualified tables of a connection with no database exist nowhere: a delete would find nothing
                    // and a create would fail on its first statement.
                    if (database is null && tables.Any(table => table.Schema is null))
                    {
                        throw new InvalidOperationException(
                            $"{operation} needs a database: the connection selects none, so name one in the connection "
                                + "string or map every table with a schema. No DDL ran."
                        );
                    }
                    foreach (string name in SessionLockNames(schema, tables, database))
                    {
                        locked = true;
                        await AcquireAsync(operation, connection, schema, name, cancellationToken).ConfigureAwait(false);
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
        SessionLockedSchema schema,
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

    // A failed release must not hide the operation's own outcome or exception. The connection is kept out of the pool
    // instead: a pool without reset (Connection Reset=false) would hand the locks to its next rent.
    private static async Task ReleaseQuietlyAsync(DatabaseConnection connection, SessionLockedSchema schema)
    {
        try
        {
            await connection.CreateCommand(schema.ReleaseLocks).ExecuteAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (DatabaseException)
        {
            schema.LocksNotReleased(connection);
        }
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
        TransactionalSchema schema,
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

    // Set by an attempt whose cleanup of the tables it created failed.
    private sealed class CleanupOutcome
    {
        public bool Failed { get; set; }
    }
}
