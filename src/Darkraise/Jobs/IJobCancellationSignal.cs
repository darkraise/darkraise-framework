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
    /// Removes a job's registration once its execution has finished, but only while the registration is still
    /// <paramref name="cancellationTokenSource"/>. A stale execution and the re-run of the same job can be alive in one
    /// process at once; the stale one ending must not remove the re-run's registration, or a cancellation request
    /// would no longer reach the re-run.
    /// </summary>
    /// <remarks>
    /// The default removes the registration by <paramref name="jobId"/> alone, as <see cref="Unregister(string)"/> does.
    /// </remarks>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="cancellationTokenSource">The token source the finished execution registered.</param>
    void Unregister(string jobId, CancellationTokenSource cancellationTokenSource) => Unregister(jobId);

    /// <summary>
    /// Requests cancellation of a job running in this process.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns>True if the job was running here and was signalled; otherwise false.</returns>
    bool TryCancel(string jobId);
}
