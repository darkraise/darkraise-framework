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
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    Task CreateJobAsync(JobRecord job, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a job by its identifier.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The job record, or null if not found.</returns>
    Task<JobRecord?> GetJobAsync(string jobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an existing job record, but only if its persisted state still matches
    /// <paramref name="expectedState"/>.
    /// </summary>
    /// <param name="job">The job record with updated values.</param>
    /// <param name="expectedState">The state the caller observed when it read the job.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <remarks>
    /// A store that keeps claims (<see cref="FileJobStorage"/> and the database store) also refuses the update when the
    /// persisted job carries a claim other than the one on <paramref name="job"/>, so a worker that lost its claim
    /// cannot complete the job.
    /// </remarks>
    /// <returns>
    /// True if the update was applied; false if the job no longer exists or another writer
    /// already moved it out of <paramref name="expectedState"/>.
    /// </returns>
    Task<bool> UpdateJobAsync(JobRecord job, JobState expectedState, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a job record.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    Task DeleteJobAsync(string jobId, CancellationToken cancellationToken = default);

    // --- Querying ---

    /// <summary>
    /// Gets jobs by their current state.
    /// </summary>
    /// <param name="state">The state to filter by.</param>
    /// <param name="skip">Number of records to skip.</param>
    /// <param name="take">Number of records to take.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A list of matching job records.</returns>
    Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(
        JobState state,
        int skip = 0,
        int take = 50,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Atomically fetches and claims the next enqueued job for processing.
    /// </summary>
    /// <param name="serverName">The server name claiming the job.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The claimed job record, or null if no jobs are available.</returns>
    Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Renews the claim a server holds on a job it is processing: records <paramref name="now"/> as the job's last
    /// heartbeat, on the stored record and on <paramref name="job"/>, and changes nothing else.
    /// </summary>
    /// <remarks>
    /// A store that does not override this method keeps no heartbeat: the default returns true and writes nothing,
    /// so an abandoned job is judged by its start time alone, as before claims existed. A store that decorates
    /// another must forward this method to it, or it silently falls back to the default. The claim fields are
    /// internal to the <c>Darkraise</c> assembly, so a store outside it cannot honour the claim yet.
    /// </remarks>
    /// <param name="job">The job as the claiming server fetched it.</param>
    /// <param name="now">The time of the heartbeat.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// True if the claim was renewed; false if the job no longer exists, is no longer
    /// <see cref="JobState.Processing"/>, or was claimed again by another fetch.
    /// </returns>
    Task<bool> RenewClaimAsync(JobRecord job, DateTime now, CancellationToken cancellationToken = default) =>
        Task.FromResult(true);

    /// <summary>
    /// Gets scheduled jobs that are due for execution.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A list of due scheduled jobs.</returns>
    Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(DateTime now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically fetches all due scheduled jobs and transitions them to
    /// <see cref="JobState.Enqueued"/> in a single storage operation.
    /// </summary>
    /// <param name="now">The current time used to determine which jobs are due.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The jobs that were transitioned, already updated in storage.</returns>
    Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Gets failed jobs that are ready for retry.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A list of jobs ready for retry.</returns>
    Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(DateTime now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets continuation jobs awaiting the specified parent job.
    /// </summary>
    /// <param name="parentJobId">The parent job identifier.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A list of continuation job records.</returns>
    Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(string parentJobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets aggregate statistics about all jobs.
    /// </summary>
    /// <returns>Job statistics.</returns>
    Task<JobStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default);

    // --- Recurring Jobs ---

    /// <summary>
    /// Creates or updates a recurring job definition.
    /// </summary>
    /// <param name="recurringJob">The recurring job record.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a recurring job by its identifier.
    /// </summary>
    /// <param name="recurringJobId">The recurring job identifier.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The recurring job record, or null if not found.</returns>
    Task<RecurringJobRecord?> GetRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets all recurring job definitions.
    /// </summary>
    /// <returns>A list of all recurring job records.</returns>
    Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a recurring job definition.
    /// </summary>
    /// <param name="recurringJobId">The recurring job identifier.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    Task DeleteRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores <paramref name="recurringJob"/>, but only if the stored recurring job still exists and its
    /// <see cref="RecurringJobRecord.NextExecutionAt"/> still equals <paramref name="expectedNextExecutionAt"/>, so
    /// that of two schedulers that read the same due occurrence only one advances it and fires it.
    /// </summary>
    /// <remarks>
    /// A store that does not override this method gets a default that upserts the record and returns true, so two
    /// schedulers over it can both fire one occurrence, and an advance can recreate a recurring job removed meanwhile,
    /// as before this method existed. A store that decorates another must forward this method to it, or it silently
    /// falls back to the default.
    /// </remarks>
    /// <param name="recurringJob">The recurring job record with its advanced values.</param>
    /// <param name="expectedNextExecutionAt">The next execution time the caller read before changing the record.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    /// True if the record was stored; false if the recurring job no longer exists or its next execution time was
    /// changed by another writer, in which case nothing was written.
    /// </returns>
    async Task<bool> TryAdvanceRecurringJobAsync(
        RecurringJobRecord recurringJob,
        DateTime? expectedNextExecutionAt,
        CancellationToken cancellationToken = default
    )
    {
        await UpsertRecurringJobAsync(recurringJob, cancellationToken);
        return true;
    }

    // --- History ---

    /// <summary>
    /// Adds a history entry for a job.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="entry">The history entry to add.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the state transition history for a job.
    /// </summary>
    /// <param name="jobId">The job identifier.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A list of history entries.</returns>
    Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(string jobId, CancellationToken cancellationToken = default);

    // --- Maintenance ---

    /// <summary>
    /// Purges old completed and failed jobs based on retention policies.
    /// </summary>
    /// <param name="completedBefore">Purge completed jobs older than this time.</param>
    /// <param name="failedBefore">Purge failed jobs older than this time.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The number of purged jobs.</returns>
    Task<int> PurgeJobsAsync(DateTime completedBefore, DateTime failedBefore, CancellationToken cancellationToken = default);

    /// <summary>
    /// Re-enqueues every <see cref="JobState.Processing"/> job whose last heartbeat, or its start time when it has
    /// none, is at or before <paramref name="abandonedBefore"/>: its state becomes <see cref="JobState.Enqueued"/>
    /// and its start time, server name, cancellation request and claim are cleared.
    /// </summary>
    /// <remarks>
    /// A store that does not override this method gets a default that reads the processing jobs and re-enqueues each
    /// through <see cref="UpdateJobAsync"/>, so the decision and the write are not one operation and a renewal can
    /// fall between them. A store that decorates another must forward this method to it, or it silently falls back
    /// to the default. The claim fields are internal to the <c>Darkraise</c> assembly, so a store outside it cannot
    /// honour the claim yet.
    /// </remarks>
    /// <param name="abandonedBefore">The latest heartbeat or start time at which a job counts as abandoned.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The jobs that were re-enqueued, as stored.</returns>
    async Task<IReadOnlyList<JobRecord>> RequeueAbandonedJobsAsync(
        DateTime abandonedBefore,
        CancellationToken cancellationToken = default
    )
    {
        var processing = await GetJobsByStateAsync(JobState.Processing, 0, int.MaxValue, cancellationToken);
        var requeued = new List<JobRecord>();

        foreach (var job in processing)
        {
            if ((job.HeartbeatAt ?? job.StartedAt) is not { } lastSeen || lastSeen > abandonedBefore)
                continue;

            job.State = JobState.Enqueued;
            job.StartedAt = null;
            job.ServerName = null;
            // The requested cancellation never took effect — the server carrying it died. Leaving
            // the marker set would let the re-run finish and record Succeeded on a job the caller
            // was told had been cancelled.
            job.CancellationRequestedAt = null;

            if (!await UpdateJobAsync(job, JobState.Processing, cancellationToken))
                continue;

            job.ClaimId = null;
            job.HeartbeatAt = null;
            requeued.Add(job);
        }

        return requeued;
    }
}
