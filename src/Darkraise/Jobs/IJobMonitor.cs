namespace Darkraise.Jobs;

/// <summary>
/// Monitoring API for querying job status and statistics.
/// </summary>
public interface IJobMonitor
{
    /// <summary>
    /// Gets a job by its identifier.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns>The job record, or null if not found.</returns>
    Task<JobRecord?> GetJobAsync(string jobId);

    /// <summary>
    /// Gets jobs by their current state.
    /// </summary>
    /// <param name="state">The job state to filter by.</param>
    /// <param name="skip">Number of records to skip.</param>
    /// <param name="take">Number of records to take.</param>
    /// <returns>A list of matching job records.</returns>
    Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(JobState state, int skip = 0, int take = 50);

    /// <summary>
    /// Gets all recurring job definitions.
    /// </summary>
    /// <returns>A list of recurring job records.</returns>
    Task<IReadOnlyList<RecurringJobRecord>> GetRecurringJobsAsync();

    /// <summary>
    /// Gets the state transition history for a job.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns>A list of history entries.</returns>
    Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(string jobId);

    /// <summary>
    /// Gets aggregate statistics about all jobs.
    /// </summary>
    /// <returns>Job statistics.</returns>
    Task<JobStatistics> GetStatisticsAsync();
}
