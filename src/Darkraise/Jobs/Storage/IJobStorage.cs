namespace Darkraise.Jobs.Storage;

/// <summary>
/// Storage interface for persisting and querying background jobs.
/// </summary>
public interface IJobStorage
{
    // --- Job CRUD ---

    /// <summary>
    /// Creates a new job record.
    /// </summary>
    /// <param name="job">The job record to create.</param>
    Task CreateJobAsync(JobRecord job);

    /// <summary>
    /// Gets a job by its identifier.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns>The job record, or null if not found.</returns>
    Task<JobRecord?> GetJobAsync(string jobId);

    /// <summary>
    /// Updates an existing job record.
    /// </summary>
    /// <param name="job">The job record with updated values.</param>
    Task UpdateJobAsync(JobRecord job);

    /// <summary>
    /// Deletes a job record.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    Task DeleteJobAsync(string jobId);

    // --- Querying ---

    /// <summary>
    /// Gets jobs by their current state.
    /// </summary>
    /// <param name="state">The state to filter by.</param>
    /// <param name="skip">Number of records to skip.</param>
    /// <param name="take">Number of records to take.</param>
    /// <returns>A list of matching job records.</returns>
    Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(JobState state, int skip = 0, int take = 50);

    /// <summary>
    /// Atomically fetches and claims the next enqueued job for processing.
    /// </summary>
    /// <param name="serverName">The server name claiming the job.</param>
    /// <returns>The claimed job record, or null if no jobs are available.</returns>
    Task<JobRecord?> FetchNextJobAsync(string serverName);

    /// <summary>
    /// Gets scheduled jobs that are due for execution.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>A list of due scheduled jobs.</returns>
    Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(DateTime now);

    /// <summary>
    /// Atomically fetches all due scheduled jobs and transitions them to
    /// <see cref="JobState.Enqueued"/> in a single storage operation.
    /// </summary>
    /// <param name="now">The current time used to determine which jobs are due.</param>
    /// <returns>The jobs that were transitioned, already updated in storage.</returns>
    Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(DateTime now);

    /// <summary>
    /// Gets failed jobs that are ready for retry.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <returns>A list of jobs ready for retry.</returns>
    Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(DateTime now);

    /// <summary>
    /// Gets continuation jobs awaiting the specified parent job.
    /// </summary>
    /// <param name="parentJobId">The parent job identifier.</param>
    /// <returns>A list of continuation job records.</returns>
    Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(string parentJobId);

    /// <summary>
    /// Gets aggregate statistics about all jobs.
    /// </summary>
    /// <returns>Job statistics.</returns>
    Task<JobStatistics> GetStatisticsAsync();

    // --- Recurring Jobs ---

    /// <summary>
    /// Creates or updates a recurring job definition.
    /// </summary>
    /// <param name="recurringJob">The recurring job record.</param>
    Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob);

    /// <summary>
    /// Gets a recurring job by its identifier.
    /// </summary>
    /// <param name="recurringJobId">The recurring job identifier.</param>
    /// <returns>The recurring job record, or null if not found.</returns>
    Task<RecurringJobRecord?> GetRecurringJobAsync(string recurringJobId);

    /// <summary>
    /// Gets all recurring job definitions.
    /// </summary>
    /// <returns>A list of all recurring job records.</returns>
    Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync();

    /// <summary>
    /// Deletes a recurring job definition.
    /// </summary>
    /// <param name="recurringJobId">The recurring job identifier.</param>
    Task DeleteRecurringJobAsync(string recurringJobId);

    // --- History ---

    /// <summary>
    /// Adds a history entry for a job.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="entry">The history entry to add.</param>
    Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry);

    /// <summary>
    /// Gets the state transition history for a job.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <returns>A list of history entries.</returns>
    Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(string jobId);

    // --- Maintenance ---

    /// <summary>
    /// Purges old completed and failed jobs based on retention policies.
    /// </summary>
    /// <param name="completedBefore">Purge completed jobs older than this time.</param>
    /// <param name="failedBefore">Purge failed jobs older than this time.</param>
    /// <returns>The number of purged jobs.</returns>
    Task<int> PurgeJobsAsync(DateTime completedBefore, DateTime failedBefore);
}
