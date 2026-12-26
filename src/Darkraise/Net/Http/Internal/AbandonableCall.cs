namespace Darkraise.Net.Http.Internal;

/// <summary>Waits for code of the application that may never end: an authenticator.</summary>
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
            _ = task.ContinueWith(
                static abandoned =>
                {
                    _ = abandoned.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
            throw;
        }
    }
}
