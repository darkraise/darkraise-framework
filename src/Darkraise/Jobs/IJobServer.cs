namespace Darkraise.Jobs;

/// <summary>
/// Server that processes background jobs.
/// </summary>
public interface IJobServer : IDisposable, IAsyncDisposable
{
    /// <summary>
    /// Gets whether the server is currently running.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Starts the job server.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops the job server gracefully.
    /// </summary>
    Task StopAsync();
}
