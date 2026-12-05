using System.Buffers.Binary;
using System.Data;
using System.Diagnostics.CodeAnalysis;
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
/// after the other; a transient failure replays the whole operation under the context's retries.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class SchemaManager(DbContext context)
{
    /// <summary>Creates the model's tables when none exists.</summary>
    /// <returns>True when the tables were created; false when every one already existed.</returns>
    /// <exception cref="InvalidOperationException">
    /// The context has a transaction, the model's tables cannot be created, or only some of them exist.
    /// </exception>
    public async Task<bool> EnsureCreatedAsync(CancellationToken cancellationToken)
    {
        const string operation = nameof(DatabaseFacade.EnsureCreatedAsync);
        RefuseTransaction(operation);
        RuntimeModel model = context.GetModel();
        DatabaseProvider provider = context.Options.Provider!;
        IReadOnlyList<SqlTable> tables = SchemaOperations.Tables(model);
        // Every DDL check runs here, before any statement.
        string[] ddl = [.. SchemaOperations.Create(model, provider.Mapping.MaxIdentifierBytes).Select(provider.Dialect.Generate)];
        if (tables.Count == 0)
            return false;
        return await RunAsync(
                operation,
                tables,
                (connection, existing, names, token) => CreateTablesAsync(connection, existing, names, ddl, token),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>Drops the model's tables, never a schema, in one statement.</summary>
    /// <returns>True when any of the tables existed; false when none did.</returns>
    /// <exception cref="InvalidOperationException">The context has a transaction.</exception>
    public async Task<bool> EnsureDeletedAsync(CancellationToken cancellationToken)
    {
        const string operation = nameof(DatabaseFacade.EnsureDeletedAsync);
        RefuseTransaction(operation);
        IReadOnlyList<SqlTable> tables = SchemaOperations.Tables(context.GetModel());
        if (tables.Count == 0)
            return false;
        string drop = context.Options.Provider!.Dialect.Generate(new DropTableOperation(tables));
        return await RunAsync(
                operation,
                tables,
                async (connection, existing, _, token) =>
                {
                    if (existing.Count == 0)
                        return false;
                    await connection.CreateCommand(drop).ExecuteAsync(token).ConfigureAwait(false);
                    return true;
                },
                cancellationToken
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
        // Standard SQL quoting, the same in every process whatever the provider, so the key depends on the names alone.
        string[] names =
        [
            .. tables.Select(table =>
                table.Schema is null ? Quoted(table.Name) : Quoted(table.Schema) + "." + Quoted(table.Name)
            ),
        ];
        Array.Sort(names, StringComparer.Ordinal);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', names)));
        return BinaryPrimitives.ReadInt64BigEndian(hash);

        static string Quoted(string identifier) => "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private void RefuseTransaction(string operation)
    {
        if (context.Connection.Transaction is not null)
        {
            throw new InvalidOperationException(
                $"{operation} cannot run inside a transaction: commit or roll back the context's transaction first."
            );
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

    // The detector and the retries around every attempt.
    private async Task<bool> RunAsync(
        string operation,
        IReadOnlyList<SqlTable> tables,
        Func<DatabaseConnection, HashSet<string>, string[], CancellationToken, Task<bool>> work,
        CancellationToken cancellationToken
    )
    {
        ConcurrencyDetector.Scope scope = context.StateManager.EnterAsyncOperation(operation);
        try
        {
            return context.OperationRetries is { } retrying
                ? await retrying
                    .RetryOperationAsync(token => AttemptAsync(operation, tables, work, token), cancellationToken)
                    .ConfigureAwait(false)
                : await AttemptAsync(operation, tables, work, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            scope.Dispose();
            await context.LeaveAsync().ConfigureAwait(false);
        }
    }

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
                        DatabaseCommand lockCommand = connection.CreateCommand(schema.LockStatement);
                        lockCommand.Parameters.Add(LockKey(tables));
                        await lockCommand.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                        HashSet<string> existing = await ExistingAsync(connection, schema, names, cancellationToken)
                            .ConfigureAwait(false);
                        result = await work(connection, existing, names, cancellationToken).ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    catch
                    {
                        await RollBackQuietlyAsync(transaction).ConfigureAwait(false);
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

    // The original failure is the one thrown; a failing ROLLBACK cannot add anything the caller can act on.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Clean-up after a failure.")]
    private static async Task RollBackQuietlyAsync(DatabaseTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception) { }
    }
}
