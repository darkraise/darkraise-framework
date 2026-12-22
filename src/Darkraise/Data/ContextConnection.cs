using System.Data;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers;
using Darkraise.Data.Sql;

namespace Darkraise.Data;

/// <summary>
/// The context's connection for one operation: rented from the provider's source when the operation starts and
/// returned when it ends, whether it succeeded or failed, so nothing is held between operations. While a user transaction
/// is open, every operation runs on the transaction's connection instead, which the transaction returns when it ends.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class ContextConnection(DbContext context)
{
    private DatabaseConnection? rented;

    /// <summary>The context this connection serves.</summary>
    public DbContext Context => context;

    /// <summary>The command log, or null when the options name no logger.</summary>
    public ContextLog? Log { get; } =
        context.Options.Logger is { } logger ? new ContextLog(logger, context.Options.SensitiveDataLogging) : null;

    /// <summary>The open user transaction, or null.</summary>
    public ContextTransaction? Transaction { get; private set; }

    /// <param name="operation">The operation that needs the connection, named when an open stream holds it.</param>
    /// <param name="cancellationToken">Cancels renting.</param>
    /// <exception cref="InvalidOperationException">
    /// An open stream holds the connection, the options name no provider, a connection is already rented, or the open
    /// transaction is marked failed.
    /// </exception>
    public async ValueTask<DatabaseConnection> RentAsync(string operation, CancellationToken cancellationToken)
    {
        Log?.BeginOperation();
        context.Hold.ThrowIfHeld(operation);
        if (Transaction is { } open)
        {
            open.ThrowIfFailed();
            return new TransactionConnection(open, context.Options.Provider!.Dialect);
        }
        if (rented is not null)
            throw new InvalidOperationException("The context's connection is already rented by another operation.");
        DatabaseProvider provider =
            context.Options.Provider
            ?? throw new InvalidOperationException(
                "The context's options name no database provider; build them with a provider's Use method."
            );
        DatabaseConnection opened = await provider.Source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // On the unlogged connection: the check is the provider's, not one of the operation's statements.
            await provider.CheckServerAsync(opened, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await opened.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        rented = Log is null ? opened : Log.Wrap(opened);
        return rented;
    }

    /// <summary>Rents the connection a user transaction keeps until it ends; a failed begin returns it at once.</summary>
    /// <exception cref="InvalidOperationException">A transaction is already open.</exception>
    public async ValueTask<ContextTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken
    )
    {
        if (Transaction is not null)
        {
            throw new InvalidOperationException(
                "A transaction is already open on this context; commit, roll back or dispose it before beginning another."
            );
        }
        DatabaseConnection connection = await RentAsync(nameof(BeginTransactionAsync), cancellationToken).ConfigureAwait(false);
        DatabaseTransaction transaction;
        try
        {
            transaction = await connection.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await ReturnAsync().ConfigureAwait(false);
            throw;
        }
        rented = null;
        Transaction = new ContextTransaction(this, connection, transaction);
        return Transaction;
    }

    /// <summary>Ends <paramref name="transaction"/>'s hold on its connection and returns the connection.</summary>
    public async ValueTask EndTransactionAsync(ContextTransaction transaction)
    {
        if (!ReferenceEquals(Transaction, transaction))
            return;
        Transaction = null;
        await transaction.Connection.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Returns the rented connection, if any; called in a <c>finally</c> by every operation that rented one.</summary>
    public async ValueTask ReturnAsync()
    {
        DatabaseConnection? connection = rented;
        rented = null;
        if (connection is not null)
            await connection.DisposeAsync().ConfigureAwait(false);
    }

    // An operation inside a user transaction runs on the transaction's connection through this view: the RELEASE SAVEPOINT
    // the last save left pending travels at the head of the next command or batch, so it costs no round trip, and its
    // result is read before the reader is handed back, so the caller sees only its own statements (spec §3.6).
    private sealed class TransactionConnection(ContextTransaction transaction, SqlDialect dialect) : DatabaseConnection
    {
        internal override bool IsBroken => transaction.Connection.IsBroken;

        public override DatabaseCommand CreateCommand(string sql)
        {
            if (transaction.PendingRelease is null)
                return transaction.Connection.CreateCommand(sql);
            var batch = new ReleasingBatch(transaction, dialect);
            return new ReleasingCommand(batch, batch.Add(sql));
        }

        public override DatabaseBatch CreateBatch() =>
            transaction.PendingRelease is null ? transaction.Connection.CreateBatch() : new ReleasingBatch(transaction, dialect);

        public override ValueTask<DatabaseTransaction> BeginTransactionAsync(
            IsolationLevel isolationLevel,
            CancellationToken cancellationToken = default
        ) => throw new InvalidOperationException("A transaction is already open on this context.");

        // A pending release leads the script in the same simple Query, so a failed release skips the script as it skips
        // a batch's statements.
        internal override ValueTask<long> ExecuteScriptAsync(
            string sql,
            bool mayCommitUnseen,
            CancellationToken cancellationToken
        )
        {
            if (transaction.PendingRelease is not { } release)
                return transaction.Connection.ExecuteScriptAsync(sql, mayCommitUnseen, cancellationToken);
            transaction.PendingRelease = null;
            return transaction.Connection.ExecuteScriptAsync(
                $"{dialect.ReleaseSavepoint(release)};\n{sql}",
                mayCommitUnseen,
                cancellationToken
            );
        }

        // The transaction returns its connection when it ends.
        public override ValueTask DisposeAsync() => default;
    }

    private sealed class ReleasingCommand(ReleasingBatch batch, ParameterWriter parameters) : DatabaseCommand
    {
        public override ParameterWriter Parameters => parameters;

        // It runs inside the user's transaction, where the flag says nothing.
        internal override void MayCommitUnseen() { }

        public override ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default) =>
            batch.ExecuteAsync(cancellationToken);

        public override ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default) =>
            batch.ExecuteReaderAsync(cancellationToken);
    }

    private sealed class ReleasingBatch : DatabaseBatch
    {
        private readonly ContextTransaction transaction;
        private readonly DatabaseBatch inner;

        public ReleasingBatch(ContextTransaction transaction, SqlDialect dialect)
        {
            this.transaction = transaction;
            inner = transaction.Connection.CreateBatch();
            inner.Add(dialect.ReleaseSavepoint(transaction.PendingRelease!));
        }

        public override ParameterWriter Add(string sql) => inner.Add(sql);

        public override async ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            RowReader reader = await ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                long total = 0;
                do
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
                    total += Math.Max(0, reader.RecordsAffected);
                } while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));
                return total;
            }
        }

        public override async ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default)
        {
            transaction.PendingRelease = null;
            RowReader reader = await inner.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
                if (!await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
                    throw new DatabaseProtocolException("The batch answered its RELEASE SAVEPOINT and nothing else.");
                return reader;
            }
            catch
            {
                await reader.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
    }
}
