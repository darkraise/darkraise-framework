using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Connections;

// Runs the application's Credentials callback for a connect. The connect's clock stands meanwhile, and nothing the callback
// does or fails to do holds the connect up once that has ended.
[Experimental("DRREMOTE001")]
internal static class ProxyCredentialsPrompt
{
    // Returns what the callback gave, and throws what it threw, unchanged. `hangUp` completes when the connection the answer
    // is for has ended; the callback is left alone then and the result is null, so the caller looks at `hangUp` first.
    public static async Task<ProxyCredentials?> AskAsync(
        Func<ProxyCredentialsRequest, CancellationToken, ValueTask<ProxyCredentials?>> credentials,
        RemoteEndpoint proxy,
        RemoteDeadline? deadline,
        Task? hangUp,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Never disposed: a callback that ignores its end may use its token for as long as it runs.
        var ended = new CancellationTokenSource();
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ProxyCredentials?> asked;
        deadline?.Pause();
        try
        {
            using CancellationTokenRegistration registration = cancellationToken.UnsafeRegister(
                static state => ((TaskCompletionSource)state!).TrySetResult(),
                cancelled
            );
            asked = CallAsync(credentials, new ProxyCredentialsRequest(proxy), ended.Token);
            await Task.WhenAny(asked, cancelled.Task, hangUp ?? cancelled.Task).ConfigureAwait(false);
        }
        finally
        {
            deadline?.Resume();
        }

        if (asked.IsCompleted && !cancellationToken.IsCancellationRequested)
        {
            return await asked.ConfigureAwait(false);
        }

        _ = AbandonAsync(asked, ended);
        cancellationToken.ThrowIfCancellationRequested();
        return null;
    }

    // Yields first, so that a callback that blocks its thread blocks no more than itself, and never the thread that the
    // application connects from.
    private static async Task<ProxyCredentials?> CallAsync(
        Func<ProxyCredentialsRequest, CancellationToken, ValueTask<ProxyCredentials?>> credentials,
        ProxyCredentialsRequest request,
        CancellationToken cancellationToken
    )
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        cancellationToken.ThrowIfCancellationRequested();
        return await credentials(request, cancellationToken).ConfigureAwait(false);
    }

    // Nobody waits for the callback any more. Its token tells it so, what it returns all the same is disposed, and what it
    // throws is observed. CancelAsync, because Cancel would run the application's registrations on the connect's way out.
    private static async Task AbandonAsync(Task<ProxyCredentials?> asked, CancellationTokenSource ended)
    {
        Task cancelling = ended.CancelAsync();
        await ((Task)asked).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (asked.IsCompletedSuccessfully)
        {
            asked.Result?.Dispose();
        }

        await cancelling.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _ = asked.Exception;
        _ = cancelling.Exception;
    }
}
