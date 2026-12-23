using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Connections;

// Opens the route of a connect within the connect's deadline, which holds whatever the route does: a route may be the
// application's own, look at no token and block its thread.
[Experimental("DRREMOTE001")]
internal static class ConnectionRouteOpener
{
    // The caller owns the stream. Once the deadline's token is cancelled this throws what Translate makes of that, whatever the
    // route comes to, and a stream that comes later is closed. What the route throws before, a cancellation of a callback's own
    // included, comes out unchanged. Until this has returned or thrown, and no longer, the route's reports move on what a timeout
    // names, the phase and the host it is about, and go on to the request's progress.
    public static async Task<Stream> OpenAsync(ConnectionRoute route, ConnectionRequest request, RemoteDeadline deadline)
    {
        var progress = new RouteProgress(request.Progress, deadline);
        Task<Stream> opening = CallAsync(route, request with { Progress = progress, Deadline = deadline }, deadline.Token);
        try
        {
            // The wait looks at the token itself. A stream that is there by then is too late all the same.
            Stream stream = await opening.WaitAsync(deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            return stream;
        }
        catch (Exception) when (deadline.Token.IsCancellationRequested)
        {
            _ = CloseLateAsync(opening);
            throw deadline.Translate(new OperationCanceledException(deadline.Token));
        }
        finally
        {
            progress.End();
        }
    }

    // Yields first, so that a route that blocks its thread blocks no more than itself, and never the thread that the application
    // connects from. One that throws before it has given a task fails like any other.
    private static async Task<Stream> CallAsync(
        ConnectionRoute route,
        ConnectionRequest request,
        CancellationToken cancellationToken
    )
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        cancellationToken.ThrowIfCancellationRequested();
        return await route.OpenAsync(request, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The route gave no stream.");
    }

    // Nobody waits for the route any more. Its stream is closed, never on the connect's own way out, and what it throws is
    // observed.
    private static async Task CloseLateAsync(Task<Stream> opening)
    {
        try
        {
            Stream stream = await opening.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            await stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The connect has failed already, with what ended it.
        }
    }

    private sealed class RouteProgress(IProgress<RemoteProgress>? progress, RemoteDeadline deadline) : IProgress<RemoteProgress>
    {
        private volatile bool _hasEnded;

        public void Report(RemoteProgress value)
        {
            if (_hasEnded)
            {
                return;
            }

            deadline.Enter(value.Phase, value.Endpoint);
            RemoteDiagnostics.Report(progress, value.Phase, value.Endpoint);
        }

        public void End() => _hasEnded = true;
    }
}
