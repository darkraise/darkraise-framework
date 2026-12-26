using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>
/// The rows of a query read one at a time (plan C9, spec §3.9). Each enumerator executes the query again: its first
/// <c>MoveNextAsync</c> rents the context's connection and takes the context's hold, which it keeps until the stream
/// reaches its end, fails or is disposed; every <c>MoveNextAsync</c> enters the concurrency detector for its own step.
/// </summary>
/// <typeparam name="T">The query's element type.</typeparam>
[Experimental("DRDATA001")]
internal sealed class QueryStream<T>(DbContext context, Expression tree) : IAsyncEnumerable<T>
{
    private const string Operation = "AsAsyncEnumerable";

    /// <inheritdoc/>
    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        new Enumerator(context, tree, cancellationToken);

    private sealed class Enumerator(DbContext context, Expression tree, CancellationToken cancellationToken) : IAsyncEnumerator<T>
    {
        private readonly QueryExecutor executor = context.QueryProvider.Executor;
        private RowReader? reader;
        private bool renting;
        private bool holding;
        private bool ended;
        private bool uncomposedRaw;
        private QueryShaper<T>? shaper;

        // The results of the reader of the current attempt.
        private ElementReader<T>? elements;

        // A split query's elements, read whole before the first is yielded (spec §3.8, decision 15), and the next one's index.
        private List<T>? buffered;
        private int next;
        private ShapingContext shaping;

        // The phase of the opening, which every later step keeps: no transaction can begin or end under the hold.
        private SavePhase phase;

        public T Current { get; private set; } = default!;

        public async ValueTask<bool> MoveNextAsync()
        {
            if (ended)
                return false;
            ConcurrencyDetector.Scope scope;
            try
            {
                scope = context.StateManager.EnterAsyncOperation(Operation);
            }
            catch (ObjectDisposedException)
            {
                // The context was disposed: the stream ends, returning what it holds, and the step throws (R14).
                await AfterFailureAsync(DisposeAsync).ConfigureAwait(false);
                throw;
            }
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool row =
                    buffered is not null ? Buffered()
                    : reader is null ? await OpenAsync().ConfigureAwait(false)
                    : await NextAsync().ConfigureAwait(false);
                if (!row)
                    await EndAsync().ConfigureAwait(false);
                return row;
            }
            catch
            {
                await AfterFailureAsync(EndAsync).ConfigureAwait(false);
                throw;
            }
            finally
            {
                scope.Dispose();
                if (ended)
                    await context.LeaveAsync().ConfigureAwait(false);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (ended || !renting)
            {
                ended = true;
                return;
            }
            // Without the disposed check: a stream disposed after its context still returns the connection it holds.
            ConcurrencyDetector.Scope scope = context.StateManager.Detector.Enter(Operation);
            try
            {
                await EndAsync().ConfigureAwait(false);
            }
            finally
            {
                scope.Dispose();
                await context.LeaveAsync().ConfigureAwait(false);
            }
        }

        // The query is prepared once; only the opening (rent, hold, execute, first row) is retried (decision 12).
        private async Task<bool> OpenAsync()
        {
            QueryText text = executor.Prepare<T, T>(tree, TerminalOperator.Stream, out object?[] slots);
            if (text.Split is not null)
            {
                buffered = await executor.BufferAsync<T>(text, slots, Operation, cancellationToken).ConfigureAwait(false);
                return Buffered();
            }
            (shaper, shaping) = executor.ShaperOf<T>(text);
            uncomposedRaw = text.UncomposedRaw;
            return context.OperationRetries is { } retrying
                ? await retrying
                    .RetryOperationAsync(token => OpenAttemptAsync(text, slots, token), cancellationToken)
                    .ConfigureAwait(false)
                : await OpenAttemptAsync(text, slots, cancellationToken).ConfigureAwait(false);
        }

        private async Task<bool> OpenAttemptAsync(QueryText text, object?[] slots, CancellationToken token)
        {
            context.Connection.Transaction?.ThrowIfFailed();
            bool inUserTransaction = context.Connection.Transaction is not null;
            phase = QueryExecutor.RentPhase(text);
            try
            {
                DatabaseConnection connection = await context.Connection.RentAsync(Operation, token).ConfigureAwait(false);
                phase = QueryExecutor.SentPhase(text, inUserTransaction);
                renting = true;
                try
                {
                    context.Hold.Take(Operation);
                    holding = true;
                    DatabaseCommand command = executor.CommandOf(connection, text, slots);
                    reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
                    elements = null;
                    if (text.Binder is { } binder)
                        shaper = (QueryShaper<T>)binder.ShaperFor(reader);
                    return await ReadAsync(reader, token).ConfigureAwait(false);
                }
                catch
                {
                    // A failed attempt leaves nothing open, so the next one starts as the first did.
                    await AfterFailureAsync(ReleaseAsync).ConfigureAwait(false);
                    throw;
                }
            }
            catch (DatabaseException error)
            {
                if (executor.Classify(error, Operation, phase) is { } wrapped)
                    throw wrapped;
                throw;
            }
        }

        private bool Buffered()
        {
            if (next == buffered!.Count)
                return false;
            Current = buffered[next++];
            return true;
        }

        private async Task<bool> NextAsync()
        {
            try
            {
                return await ReadAsync(reader!, cancellationToken).ConfigureAwait(false);
            }
            catch (DatabaseException error)
            {
                if (executor.Classify(error, Operation, phase) is { } wrapped)
                    throw wrapped;
                throw;
            }
        }

        private async Task<bool> ReadAsync(RowReader rows, CancellationToken token)
        {
            elements ??= new ElementReader<T>(rows, shaper!, shaping);
            if (!await elements.MoveNextAsync(token).ConfigureAwait(false))
            {
                if (uncomposedRaw)
                    await QueryExecutor.ReadLaterResultsAsync(rows, token).ConfigureAwait(false);
                return false;
            }
            Current = elements.Current;
            return true;
        }

        // §3.9's order: the reader, the connection, the hold, a deferred transaction disposal; the caller then leaves the
        // detector, then the context.
        private async ValueTask EndAsync()
        {
            ended = true;
            Current = default!;
            await ReleaseAsync().ConfigureAwait(false);
        }

        // The reader, the connection and the hold, then a transaction disposal deferred while this stream held them.
        private async ValueTask ReleaseAsync()
        {
            bool held = holding;
            try
            {
                await CloseAsync().ConfigureAwait(false);
            }
            finally
            {
                // A user transaction disposed while this stream held its connection ends now (plan C9); a stream that never
                // took the hold (refused by another's) leaves it to the holder, whose reader may still be open.
                if (held && context.Connection.Transaction is { } transaction)
                    await transaction.CompleteDeferredDisposalAsync().ConfigureAwait(false);
            }
        }

        // The clean-up after a failure: one that fails too is logged, so the caller receives the first failure.
        [SuppressMessage(
            "Design",
            "CA1031:Do not catch general exception types",
            Justification = "The failure being handled is rethrown by the caller; the clean-up's own is logged."
        )]
        private async ValueTask AfterFailureAsync(Func<ValueTask> cleanUp)
        {
            try
            {
                await cleanUp().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                context.Options.Logger?.Warning(
                    $"Ending the stream started by '{Operation}' after its failure failed too ({error.GetType().Name}); the "
                        + "first failure is the one thrown.",
                    error
                );
            }
        }

        private async ValueTask CloseAsync()
        {
            RowReader? open = reader;
            reader = null;
            try
            {
                if (open is not null)
                    await open.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    // Only a rent of this enumerator's own: a refused rent leaves another holder's connection alone.
                    if (renting)
                    {
                        renting = false;
                        await context.Connection.ReturnAsync().ConfigureAwait(false);
                    }
                }
                finally
                {
                    if (holding)
                    {
                        holding = false;
                        context.Hold.Release();
                    }
                }
            }
        }
    }
}
