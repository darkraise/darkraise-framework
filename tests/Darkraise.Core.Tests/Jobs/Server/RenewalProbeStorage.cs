using Darkraise.Jobs;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Server;

// Forwards every member, the claim methods included, and signals when a renewal or an update has returned.
// Calls counts every forwarded call; OnGet runs before each GetJobAsync reaches the inner store, and OnFetch,
// OnScheduledFetch and OnRecurringRead run synchronously on the calling thread before each FetchNextJobAsync,
// FetchAndEnqueueDueScheduledJobsAsync and GetAllRecurringJobsAsync is forwarded.
internal sealed class RenewalProbeStorage(IJobStorage inner) : IJobStorage
{
    private readonly object _gate = new();
    private readonly Dictionary<int, TaskCompletionSource> _renewals = [];
    private readonly Dictionary<(string JobId, JobState State), TaskCompletionSource<bool>> _updates = [];
    private int _renewalCalls;
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public Func<JobRecord, DateTime, CancellationToken, Task<bool>>? OnRenew { get; set; }

    public Func<string, Task>? OnGet { get; set; }

    public Action? OnFetch { get; set; }

    public Action? OnScheduledFetch { get; set; }

    public Action? OnRecurringRead { get; set; }

    public Task RenewalCompleted(int count)
    {
        lock (_gate)
            return RenewalSignal(count).Task;
    }

    public Task<bool> UpdateReturned(string jobId, JobState state)
    {
        lock (_gate)
            return UpdateSignal(jobId, state).Task;
    }

    public async Task<bool> RenewClaimAsync(JobRecord job, DateTime now, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        int call;
        lock (_gate)
            call = ++_renewalCalls;
        try
        {
            var onRenew = OnRenew;
            return onRenew is null
                ? await inner.RenewClaimAsync(job, now, cancellationToken)
                : await onRenew(job, now, cancellationToken);
        }
        finally
        {
            lock (_gate)
                RenewalSignal(call).TrySetResult();
        }
    }

    public async Task<bool> UpdateJobAsync(JobRecord job, JobState expectedState, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        var state = job.State;
        var applied = await inner.UpdateJobAsync(job, expectedState, cancellationToken);
        lock (_gate)
            UpdateSignal(job.Id, state).TrySetResult(applied);
        return applied;
    }

    private T Count<T>(T call)
    {
        Interlocked.Increment(ref _calls);
        return call;
    }

    private TaskCompletionSource RenewalSignal(int count)
    {
        if (!_renewals.TryGetValue(count, out var signal))
        {
            signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _renewals[count] = signal;
        }
        return signal;
    }

    private TaskCompletionSource<bool> UpdateSignal(string jobId, JobState state)
    {
        if (!_updates.TryGetValue((jobId, state), out var signal))
        {
            signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _updates[(jobId, state)] = signal;
        }
        return signal;
    }

    public Task<IReadOnlyList<JobRecord>> RequeueAbandonedJobsAsync(
        DateTime abandonedBefore,
        CancellationToken cancellationToken = default
    ) => Count(inner.RequeueAbandonedJobsAsync(abandonedBefore, cancellationToken));

    public Task<bool> TryAdvanceRecurringJobAsync(
        RecurringJobRecord recurringJob,
        DateTime? expectedNextExecutionAt,
        CancellationToken cancellationToken = default
    ) => Count(inner.TryAdvanceRecurringJobAsync(recurringJob, expectedNextExecutionAt, cancellationToken));

    public Task CreateJobAsync(JobRecord job, CancellationToken cancellationToken = default) =>
        Count(inner.CreateJobAsync(job, cancellationToken));

    public async Task<JobRecord?> GetJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);
        if (OnGet is { } onGet)
            await onGet(jobId);
        return await inner.GetJobAsync(jobId, cancellationToken);
    }

    public Task DeleteJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        Count(inner.DeleteJobAsync(jobId, cancellationToken));

    public Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(
        JobState state,
        int skip = 0,
        int take = 50,
        CancellationToken cancellationToken = default
    ) => Count(inner.GetJobsByStateAsync(state, skip, take, cancellationToken));

    public Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default)
    {
        OnFetch?.Invoke();
        return Count(inner.FetchNextJobAsync(serverName, cancellationToken));
    }

    public Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(DateTime now, CancellationToken cancellationToken = default) =>
        Count(inner.GetDueScheduledJobsAsync(now, cancellationToken));

    public Task<IReadOnlyList<JobRecord>> FetchAndEnqueueDueScheduledJobsAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    )
    {
        OnScheduledFetch?.Invoke();
        return Count(inner.FetchAndEnqueueDueScheduledJobsAsync(now, cancellationToken));
    }

    public Task<IReadOnlyList<JobRecord>> GetJobsReadyForRetryAsync(
        DateTime now,
        CancellationToken cancellationToken = default
    ) => Count(inner.GetJobsReadyForRetryAsync(now, cancellationToken));

    public Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(
        string parentJobId,
        CancellationToken cancellationToken = default
    ) => Count(inner.GetContinuationsAsync(parentJobId, cancellationToken));

    public Task<JobStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default) =>
        Count(inner.GetStatisticsAsync(cancellationToken));

    public Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob, CancellationToken cancellationToken = default) =>
        Count(inner.UpsertRecurringJobAsync(recurringJob, cancellationToken));

    public Task<RecurringJobRecord?> GetRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default) =>
        Count(inner.GetRecurringJobAsync(recurringJobId, cancellationToken));

    public Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default)
    {
        OnRecurringRead?.Invoke();
        return Count(inner.GetAllRecurringJobsAsync(cancellationToken));
    }

    public Task DeleteRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default) =>
        Count(inner.DeleteRecurringJobAsync(recurringJobId, cancellationToken));

    public Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default) =>
        Count(inner.AddHistoryEntryAsync(jobId, entry, cancellationToken));

    public Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(string jobId, CancellationToken cancellationToken = default) =>
        Count(inner.GetJobHistoryAsync(jobId, cancellationToken));

    public Task<int> PurgeJobsAsync(
        DateTime completedBefore,
        DateTime failedBefore,
        CancellationToken cancellationToken = default
    ) => Count(inner.PurgeJobsAsync(completedBefore, failedBefore, cancellationToken));
}
