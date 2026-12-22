using System.Data;
using System.Diagnostics;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Model;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>A statement sent through the fake, with the parameters written for it.</summary>
internal readonly record struct ScriptedStatement(string Sql, RecordingParameterWriter Parameters);

/// <summary>A rented connection of a <see cref="ScriptedSource"/>; disposing it returns it.</summary>
public sealed class ScriptedConnection : DatabaseConnection
{
    private readonly ScriptedSource source;
    private string? pendingBegin;
    private ScriptedTransaction? transaction;
    private bool disposed;
    private bool broken;

    internal ScriptedConnection(ScriptedSource source) => this.source = source;

    internal ScriptedSource Source => source;

    /// <summary>Whether a failure or a <see cref="ScriptStep.RowsThenBroken"/> step left the connection unusable.</summary>
    internal override bool IsBroken => broken;

    public override DatabaseCommand CreateCommand(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        return new ScriptedCommand(this, sql);
    }

    public override DatabaseBatch CreateBatch()
    {
        source.CancelOnBatch?.Cancel();
        return new ScriptedBatch(this);
    }

    public override ValueTask<DatabaseTransaction> BeginTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(disposed, this);
        if (transaction is not null)
            throw new InvalidOperationException("A transaction is already open on this connection.");
        pendingBegin = isolationLevel switch
        {
            IsolationLevel.Unspecified => "BEGIN",
            IsolationLevel.ReadUncommitted => "BEGIN ISOLATION LEVEL READ UNCOMMITTED",
            IsolationLevel.ReadCommitted => "BEGIN ISOLATION LEVEL READ COMMITTED",
            IsolationLevel.RepeatableRead => "BEGIN ISOLATION LEVEL REPEATABLE READ",
            IsolationLevel.Serializable => "BEGIN ISOLATION LEVEL SERIALIZABLE",
            IsolationLevel.Chaos => throw new NotSupportedException("PostgreSQL has no Chaos isolation level."),
            _ => throw new ArgumentOutOfRangeException(nameof(isolationLevel)),
        };
        transaction = new ScriptedTransaction(this);
        return new ValueTask<DatabaseTransaction>(transaction);
    }

    // A script is one round trip of one statement: the next step answers it with its count or its failure.
    internal override ValueTask<long> ExecuteScriptAsync(string sql, bool mayCommitUnseen, CancellationToken cancellationToken)
    {
        if (mayCommitUnseen)
            source.RecordUnseen(sql);
        return ExecuteAsync([new(sql, new())], cancellationToken, recordParameters: false);
    }

    public override ValueTask DisposeAsync()
    {
        if (!disposed)
        {
            disposed = true;
            source.Return();
        }
        return default;
    }

    internal async ValueTask<long> ExecuteAsync(
        IReadOnlyList<ScriptedStatement> statements,
        CancellationToken cancellationToken,
        bool recordParameters = true
    )
    {
        await using RowReader reader = await ExecuteReaderAsync(statements, cancellationToken, recordParameters);
        long total = 0;
        do
        {
            while (await reader.ReadAsync(cancellationToken)) { }
            total += Math.Max(0, reader.RecordsAffected);
        } while (await reader.NextResultAsync(cancellationToken));
        return total;
    }

    internal async ValueTask<RowReader> ExecuteReaderAsync(
        IReadOnlyList<ScriptedStatement> statements,
        CancellationToken cancellationToken,
        bool recordParameters = true
    )
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        // As the driver's RunAsync: a token cancelled before the write sends nothing.
        cancellationToken.ThrowIfCancellationRequested();
        if (IsBroken)
            throw Errors.Broken("The connection is broken.");
        // As MySQL's driver: a lost transaction refuses every command before anything is written.
        if (transaction is { Lost: true })
        {
            throw new InvalidOperationException(
                "The transaction was rolled back by the server. Call RollbackAsync before running another command on this connection."
            );
        }
        List<string> sql = [];
        if (pendingBegin is not null)
        {
            sql.Add(pendingBegin);
            pendingBegin = null;
        }
        foreach (ScriptedStatement statement in statements)
            sql.Add(statement.Sql);
        ScriptStep step = source.Send(
            sql,
            recordParameters
                ? statements.Select(statement =>
                    (IReadOnlyList<(ScalarKind Kind, object? Value)>)[.. statement.Parameters.Written]
                )
                : []
        );
        return await AnswerAsync(step, statements, deferFailure: false, cancellationToken);
    }

    internal async ValueTask EndTransactionAsync(ScriptedTransaction ended, bool commit, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(transaction, ended))
            throw new InvalidOperationException("The transaction has already ended.");
        if (commit && ended.Lost)
        {
            throw new DatabaseException(
                "The transaction was rolled back by the server, so nothing was committed. Call RollbackAsync to end it.",
                isTransient: false,
                outcomeUnknown: false
            );
        }
        transaction = null;
        // As the driver: a transaction whose BEGIN was never sent ends with no round trip.
        if (pendingBegin is not null)
        {
            pendingBegin = null;
            return;
        }
        await ExecuteAsync([new(commit ? "COMMIT" : "ROLLBACK", new())], cancellationToken, recordParameters: false);
    }

    internal ValueTask DisposeTransactionAsync(ScriptedTransaction ended)
    {
        if (!ReferenceEquals(transaction, ended))
            return default;
        if (IsBroken || disposed)
        {
            transaction = null;
            pendingBegin = null;
            return default;
        }
        return EndTransactionAsync(ended, commit: false, CancellationToken.None);
    }

    internal Exception Fault(DatabaseException error)
    {
        if (error is DatabaseConnectionException or DatabaseProtocolException)
            broken = true;
        return error;
    }

    internal void MarkBroken() => broken = true;

    private async ValueTask<ScriptedReader> AnswerAsync(
        ScriptStep step,
        IReadOnlyList<ScriptedStatement> statements,
        bool deferFailure,
        CancellationToken cancellationToken
    )
    {
        switch (step)
        {
            case ScriptStep.RowsStep rows:
                return new ScriptedReader(this, statements, rows.Results, failure: null, rows.BrokenAfter);
            case ScriptStep.OkStep:
                return new ScriptedReader(this, statements, [.. statements.Select(_ => new StatementResult(0))], null, false);
            case ScriptStep.FailStep fail:
                if (fail.Breaks)
                    broken = true;
                if (fail.LosesTransaction && transaction is not null)
                    transaction.Lost = true;
                if (fail.CompletedStatements == 0 && !deferFailure)
                    throw Fault(fail.Error);
                return new ScriptedReader(
                    this,
                    statements,
                    [.. Enumerable.Repeat(new StatementResult(1), fail.CompletedStatements)],
                    fail.Error,
                    false
                );
            case ScriptStep.BlockUntilCancelledStep:
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new UnreachableException();
            case ScriptStep.BlockStep block:
                block.Reached?.TrySetResult();
                await block.Release;
                return await AnswerAsync(block.Then, statements, deferFailure, cancellationToken);
            case ScriptStep.CancelThenStep cancel:
                await cancel.Source.CancelAsync();
                return await AnswerAsync(cancel.Then, statements, deferFailure, cancellationToken);
            case ScriptStep.ThrowStep thrown:
                throw thrown.Error;
            case ScriptStep.BareCancelStep bare:
                ScriptedReader reader = await AnswerAsync(bare.Answer, statements, deferFailure: true, cancellationToken);
                reader.ThrowOnCancelledRead = true;
                return reader;
            default:
                throw new UnreachableException();
        }
    }
}
