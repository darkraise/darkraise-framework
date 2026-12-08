using Darkraise.Jobs;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs;

// Forwards only the interface's abstract members, so the default interface methods run as they would over a store
// written before them.
internal sealed class DefaultsOnlyStorage(IJobStorage inner) : IJobStorage
{
    public Task CreateJobAsync(JobRecord job, CancellationToken cancellationToken = default) =>
        inner.CreateJobAsync(job, cancellationToken);

    public Task<JobRecord?> GetJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        inner.GetJobAsync(jobId, cancellationToken);

    public Task<bool> UpdateJobAsync(JobRecord job, JobState expectedState, CancellationToken cancellationToken = default) =>
        inner.UpdateJobAsync(job, expectedState, cancellationToken);

    public Task DeleteJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        inner.DeleteJobAsync(jobId, cancellationToken);

    public Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(
        JobState state,
        int skip = 0,
        int take = 50,
        CancellationToken cancellationToken = default
    ) => inner.GetJobsByStateAsync(state, skip, take, cancellationToken);

    public Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default) =>
        inner.FetchNextJobAsync(serverName, cancellationToken);

    public Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(DateTime now, CancellationToken cancellationToken = default) =>
        inner.GetDueScheduledJobsAsync(now, cancellationToken);

    public Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    ) => inner.FetchAndEnqueueDueScheduledJobsAsync(now, cancellationToken);

    public Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    ) => inner.GetJobsReadyForRetryAsync(now, cancellationToken);

    public Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(
        string parentJobId,
        CancellationToken cancellationToken = default
    ) => inner.GetContinuationsAsync(parentJobId, cancellationToken);

    public Task<JobStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default) =>
        inner.GetStatisticsAsync(cancellationToken);

    public Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob, CancellationToken cancellationToken = default) =>
        inner.UpsertRecurringJobAsync(recurringJob, cancellationToken);

    public Task<RecurringJobRecord?> GetRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default) =>
        inner.GetRecurringJobAsync(recurringJobId, cancellationToken);

    public Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default) =>
        inner.GetAllRecurringJobsAsync(cancellationToken);

    public Task DeleteRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default) =>
        inner.DeleteRecurringJobAsync(recurringJobId, cancellationToken);

    public Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default) =>
        inner.AddHistoryEntryAsync(jobId, entry, cancellationToken);

    public Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(string jobId, CancellationToken cancellationToken = default) =>
        inner.GetJobHistoryAsync(jobId, cancellationToken);

    public Task<int> PurgeJobsAsync(
        DateTime completedBefore,
        DateTime failedBefore,
        CancellationToken cancellationToken = default
    ) => inner.PurgeJobsAsync(completedBefore, failedBefore, cancellationToken);
}
