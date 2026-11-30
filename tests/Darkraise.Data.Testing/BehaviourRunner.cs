using System.Globalization;

namespace Darkraise.Data.Testing;

public static class BehaviourRunner
{
    public static TimeSpan DefaultLimit { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Runs the test against the server on the thread pool, so a test that blocks before its first <c>await</c> is
    /// bounded too. At the limit the test's token is cancelled and the run fails, whether or not the test observes that
    /// token.
    /// </summary>
    public static async Task RunAsync(BehaviourTest test, DatabaseServer server, TimeSpan limit, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(server);
        using CancellationTokenSource limited = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limited.CancelAfter(limit);
        Task running = Task.Run(() => test.Run(server, limited.Token), CancellationToken.None);
        try
        {
            await running.WaitAsync(limit, cancellation).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsTheLimit(exception, running, limited.Token) && !cancellation.IsCancellationRequested)
        {
            await limited.CancelAsync().ConfigureAwait(false);
            string seconds = limit.TotalSeconds.ToString(CultureInfo.InvariantCulture);
            throw new BehaviourFailedException($"{test.Name} on {server.Id} did not finish within {seconds} s");
        }
    }

    // The wait timed out (a test that throws TimeoutException itself has faulted instead), or the test gave up because
    // its token was cancelled at the limit.
    private static bool IsTheLimit(Exception exception, Task running, CancellationToken limited) =>
        exception is TimeoutException
            ? !running.IsFaulted
            : exception is OperationCanceledException && limited.IsCancellationRequested;
}
