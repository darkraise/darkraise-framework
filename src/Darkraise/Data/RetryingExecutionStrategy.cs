using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data;

/// <summary>
/// The strategy of <c>EnableRetryOnFailure</c> (spec §3.9): a failure with <see cref="DatabaseException.IsTransient"/>
/// true and a known outcome is retried up to <see cref="RetrySettings.MaxRetryCount"/> times, waiting
/// <c>min(MaxRetryDelay, 2^(n-1) s × (1.0 + 0.1 × random))</c> before retry n. The last failure is thrown unchanged.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class RetryingExecutionStrategy(
    DbContext context,
    RetrySettings settings,
    Func<double> random,
    Func<TimeSpan, CancellationToken, Task> delay
) : IExecutionStrategy
{
    public Task ExecuteAsync(Func<Task> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return ExecuteAsync(
            async _ =>
            {
                await operation().ConfigureAwait(false);
                return true;
            },
            CancellationToken.None
        );
    }

    public Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return ExecuteAsync(
            async token =>
            {
                await operation(token).ConfigureAwait(false);
                return true;
            },
            cancellationToken
        );
    }

    public Task<TResult> ExecuteAsync<TResult>(Func<Task<TResult>> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return ExecuteAsync(_ => operation(), CancellationToken.None);
    }

    // A delegate run inside another's attempt is part of that attempt: the outer delegate is what runs again.
    public async Task<TResult> ExecuteAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (ExecutionAttempt.IsInside)
            return await operation(cancellationToken).ConfigureAwait(false);
        for (int retry = 1; ; retry++)
        {
            var attempt = new ExecutionAttempt();
            try
            {
                return await RunAttemptAsync(attempt, operation, cancellationToken).ConfigureAwait(false);
            }
            catch (DatabaseException error) when (retry <= settings.MaxRetryCount && IsRetried(error))
            {
                // The refusal is decided before the strategy's own transaction is disposed, which would end it uncommitted.
                if (attempt.HasOutlivingSave())
                {
                    throw new InvalidOperationException(
                        "A transient failure ended an attempt of the execution strategy's delegate, but a context that saved "
                            + "inside a transaction during that attempt is still undisposed and the transaction did not commit, "
                            + "so its tracker holds entities the database does not and the delegate was not run again: "
                            + "create and dispose the context inside the delegate, so that every attempt starts from a new one.",
                        error
                    );
                }
                await RollBackOwnTransactionAsync().ConfigureAwait(false);
                await WaitAsync(retry, error, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Runs one operation of the context (a save or a find outside a transaction), again after each transient failure.</summary>
    public async Task<TResult> RetryOperationAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken
    )
    {
        for (int retry = 1; ; retry++)
        {
            try
            {
                return await operation(cancellationToken).ConfigureAwait(false);
            }
            catch (DatabaseException error) when (retry <= settings.MaxRetryCount && IsRetried(error))
            {
                await WaitAsync(retry, error, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static bool IsRetried(DatabaseException error) => error.IsTransient && !error.OutcomeUnknown;

    // The attempt is set in this method's own flow, so it reaches the delegate and every flow the delegate starts, and
    // never the caller's.
    private static async Task<TResult> RunAttemptAsync<TResult>(
        ExecutionAttempt attempt,
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken
    )
    {
        ExecutionAttempt.Current.Value = attempt;
        try
        {
            return await operation(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            attempt.End();
        }
    }

    private Task WaitAsync(int retry, DatabaseException error, CancellationToken cancellationToken)
    {
        TimeSpan wait = Delay(retry);
        context.Connection.Log?.Retry(retry, settings.MaxRetryCount, wait, error);
        return delay(wait, cancellationToken);
    }

    // Capped in seconds before a TimeSpan is built: 2^(n-1) s passes TimeSpan.MaxValue from retry 41 on.
    private TimeSpan Delay(int retry)
    {
        double seconds = Math.Pow(2, retry - 1) * (1.0 + 0.1 * random());
        return seconds < settings.MaxRetryDelay.TotalSeconds ? TimeSpan.FromSeconds(seconds) : settings.MaxRetryDelay;
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The transaction's disposal returned its connection either way, and the database rolls back a "
            + "transaction whose connection ends; the replay runs on a new connection."
    )]
    private async Task RollBackOwnTransactionAsync()
    {
        if (context.Connection.Transaction is not { } transaction)
            return;
        try
        {
            await transaction.DisposeOrThrowAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            context.Connection.Log?.Warning(
                "Disposing the execution strategy's own transaction before a retry failed; the retry runs on a new "
                    + "connection.",
                exception
            );
        }
    }
}
