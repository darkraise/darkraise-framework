using System.Data;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data;

/// <summary>
/// The context's connection for one operation: rented from the provider's source when the operation starts and
/// returned when it ends, whether it succeeded or failed, so nothing is held between operations. While a user transaction
/// is open, every operation runs on the transaction's connection instead, which the transaction returns when it ends.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class ContextConnection(DbContextOptions options)
{
    private DatabaseConnection? rented;

    /// <summary>The open user transaction, or null.</summary>
    public ContextTransaction? Transaction { get; private set; }

    /// <exception cref="InvalidOperationException">The options name no provider, or a connection is already rented.</exception>
    public async ValueTask<DatabaseConnection> RentAsync(CancellationToken cancellationToken)
    {
        if (Transaction is { } open)
            return open.Connection;
        if (rented is not null)
            throw new InvalidOperationException("The context's connection is already rented by another operation.");
        DatabaseSource source =
            options.Provider?.Source
            ?? throw new InvalidOperationException("The context's options name no database provider; call UsePostgres.");
        rented = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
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
        DatabaseConnection connection = await RentAsync(cancellationToken).ConfigureAwait(false);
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
}
