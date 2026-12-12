using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// The wrap (spec §3.4 Batches): outside any transaction, a batch of two or more statements runs in a driver transaction
// of its own with implicit transactions on, so the calls behind a server rollback open a new implicit transaction that
// the rollback request discards, and the batch is all-or-nothing. Its state is observed from the batch's ENVCHANGEs as
// an explicit transaction's is.
[Experimental("DRDATA001")]
internal sealed class BatchWrap
{
    private static readonly string Commit = SqlServerTransaction.CommitRequest(levelSet: false);
    private static readonly string Rollback = SqlServerTransaction.RollbackRequest(levelSet: false);

    private readonly SqlServerConnection _connection;

    // "batch" or "script": what the wrap's failure messages call the request.
    private readonly string _unit;

    private BatchWrap(SqlServerConnection connection, string unit)
    {
        _connection = connection;
        _unit = unit;
    }

    internal TransactionState State { get; } = new();

    internal static async ValueTask<BatchWrap> BeginAsync(
        SqlServerConnection connection,
        string unit,
        CancellationToken cancellationToken
    )
    {
        await connection.BeginDriverTransactionAsync(level: null, cancellationToken).ConfigureAwait(false);
        var wrap = new BatchWrap(connection, unit);
        connection.WrapState = wrap.State;
        return wrap;
    }

    // The batch request never left: nothing of the batch ran, and the rollback request ends the begun transaction.
    internal async ValueTask AbandonAsync()
    {
        _connection.WrapState = null;
        await _connection.SettleEndAsync(Rollback, force: true).ConfigureAwait(false);
    }

    // Ends the wrap once the batch's response has been read to its end and returns what the batch throws, or null.
    // `error` is the response's first server error and `errorIndex` its call (null for a script); `reportError` is
    // false for a reader disposed early, whose abandoned statements' errors are not thrown. The rollback request is sent
    // after any failure even when a server rollback already set the descriptor to 0, because it is what turns implicit
    // transactions off.
    internal async ValueTask<Exception?> EndAsync(
        ErrorToken? error,
        int? errorIndex,
        bool reportError,
        CancellationToken cancellationToken
    )
    {
        _connection.WrapState = null;
        DatabaseServerException? failed = error is { } token
            ? ServerErrors.ToException(token, _connection.Options, errorIndex)
            : null;
        if (_connection.IsBroken)
        {
            // The session ended, and the server's transaction with it.
            return reportError ? failed : null;
        }

        TransactionState.Lost lost = State.State;
        if (lost == TransactionState.Lost.None && failed is null)
        {
            DriverResult result = await _connection.RunDriverRequestAsync(Commit, cancellationToken).ConfigureAwait(false);
            if (result.Committed)
            {
                await _connection.SettleEndAsync(Rollback).ConfigureAwait(false);
                return null;
            }

            await _connection.SettleEndAsync(Rollback, force: true).ConfigureAwait(false);
            if (result.Interrupted is { } interrupted)
            {
                return interrupted;
            }

            DatabaseServerException? commitError = result.Error is { } commitToken
                ? ServerErrors.ToException(commitToken, _connection.Options, statementIndex: null)
                : null;
            return new DatabaseException(
                commitError is null
                    ? $"Nothing of the {_unit} was committed: the COMMIT did not end the driver's transaction, because a BEGIN TRANSACTION of the caller's left @@TRANCOUNT above 1; the transaction was rolled back."
                    : $"Nothing of the {_unit} was committed: the COMMIT failed ({commitError.Message}); the transaction was rolled back.",
                isTransient: false,
                outcomeUnknown: false,
                commitError
            );
        }

        await _connection.SettleEndAsync(Rollback, force: true).ConfigureAwait(false);
        switch (lost)
        {
            case TransactionState.Lost.CommittedByCaller:
                return new DatabaseException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The {_unit}'s statement {State.Index} committed the driver's transaction (a COMMIT), so the statements before it may have been committed and the rest were rolled back."
                    ),
                    isTransient: false,
                    outcomeUnknown: true,
                    failed
                );
            case TransactionState.Lost.EndedByServer:
                return new DatabaseException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The server ended the driver's transaction at the {_unit}'s statement {State.Index}, so part of the {_unit} may have been committed."
                    ),
                    isTransient: false,
                    outcomeUnknown: true,
                    failed
                );
        }

        if (!reportError)
        {
            return null;
        }

        return failed
            ?? new DatabaseException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server rolled back the driver's transaction at the {_unit}'s statement {State.Index}, so nothing of the {_unit} was committed."
                ),
                isTransient: false,
                outcomeUnknown: false
            );
    }
}
