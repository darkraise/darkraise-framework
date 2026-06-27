using System.Diagnostics.CodeAnalysis;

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
    [RequiresUnreferencedCode(
        "Starts workers that resolve job types from stored names and deserialize arguments via reflection; the job and argument types must be preserved for trimming."
    )]
    [RequiresDynamicCode("Starts workers that deserialize job arguments to runtime types and invoke typed jobs via reflection.")]
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops the job server gracefully.
    /// </summary>
    Task StopAsync();
}
