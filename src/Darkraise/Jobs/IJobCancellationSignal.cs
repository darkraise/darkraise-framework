namespace Darkraise.Jobs;

/// <summary>
/// Tracks the cancellation token sources of jobs executing in this process, so a
/// cancellation request can reach a job that is already running.
/// </summary>
/// <remarks>
/// This signal is process-local. A cancellation requested against a job running on a
/// different server is recorded on the job record but does not interrupt it.
/// </remarks>
public interface IJobCancellationSignal
{
    /// <summary>
    /// Registers the token source of a job that is starting execution.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="cancellationTokenSource">The token source controlling that execution.</param>
    void Register(string jobId, CancellationTokenSource cancellationTokenSource);

    /// <summary>
    /// Removes a job's registration once its execution has finished.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    void Unregister(string jobId);

    /// <summary>
    /// Requests cancellation of a job running in this process.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns>True if the job was running here and was signalled; otherwise false.</returns>
    bool TryCancel(string jobId);
}
