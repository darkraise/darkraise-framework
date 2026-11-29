using System.Globalization;

namespace Darkraise.Data.Testing;

public static class BehaviourRunner
{
    /// <summary>Runs the test against the server; a test still running at the limit fails, whether or not it observes its token.</summary>
    public static async Task RunAsync(BehaviourTest test, DatabaseServer server, TimeSpan limit, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(server);
        Task running = test.Run(server, cancellation);
        try
        {
            await running.WaitAsync(limit, cancellation).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!running.IsCompleted)
        {
            string seconds = limit.TotalSeconds.ToString(CultureInfo.InvariantCulture);
            throw new BehaviourFailedException($"{test.Name} on {server.Id} did not finish within {seconds} s");
        }
    }
}
