namespace Darkraise.Net.Http.Internal;

/// <summary>Waits for what may never end and looks at no token: an authenticator, or a lookup of the system.</summary>
internal static class AbandonableCall
{
    /// <summary>
    /// Awaits <paramref name="call"/>, or gives up on it when the token is cancelled. What is left behind runs on by itself, and
    /// its failure is observed here, so that it does not end up in <see cref="TaskScheduler.UnobservedTaskException"/>.
    /// </summary>
    /// <exception cref="OperationCanceledException">The token was cancelled before the call ended.</exception>
    public static async ValueTask WaitAsync(ValueTask call, CancellationToken cancellationToken)
    {
        if (call.IsCompleted || !cancellationToken.CanBeCanceled)
        {
            await call.ConfigureAwait(false);
            return;
        }

        var task = call.AsTask();
        try
        {
            await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Observe(task);
            throw;
        }
    }

    /// <inheritdoc cref="WaitAsync(ValueTask, CancellationToken)"/>
    public static async Task<T> WaitAsync<T>(Task<T> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Observe(call);
            throw;
        }
    }

    private static void Observe(Task abandoned) =>
        _ = abandoned.ContinueWith(
            static ended =>
            {
                _ = ended.Exception;
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
}
