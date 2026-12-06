using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Server;

public sealed class JobShutdownWriteTests : IDisposable
{
    private readonly string _testDir = Path.Combine(
        Path.GetTempPath(),
        "darkraise_shutdown_test_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly FileJobStorage _storage;
    private readonly JobsOptions _options = new() { MaxRetries = 3, JobTimeout = TimeSpan.FromSeconds(5) };
    private readonly JobExecutor _executor;

    public JobShutdownWriteTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _testDir });
        var container = new ServiceContainer();
        container.Register(typeof(SlowJob), typeof(SlowJob), ServiceLifetime.Scoped);
        _executor = new JobExecutor(container, _storage, _options, null, Registry());
    }

    private static JobRegistry Registry()
    {
        var container = new ServiceContainer();
        container.AddJobs().AddJob<SlowJob>();
        return container.GetRequiredService<JobRegistry>();
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            try
            {
                Directory.Delete(_testDir, true);
            }
            catch { }
        }
    }

    [Fact]
    public async Task Executor_ShutdownTokenAlreadyCancelled_ReEnqueuesJob()
    {
        var job = NewJob("shutdown-1", JobState.Processing);
        await _storage.CreateJobAsync(job);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await _executor.ExecuteAsync(job, cts.Token);

        var updated = await _storage.GetJobAsync("shutdown-1");
        Assert.NotNull(updated);
        Assert.Equal(JobState.Enqueued, updated.State);
    }

    [Fact]
    public async Task Worker_TokenFiresAfterClaim_ReEnqueuesJob()
    {
        await _storage.CreateJobAsync(NewJob("shutdown-2", JobState.Enqueued));
        using var cts = new CancellationTokenSource();
        var worker = new JobWorker(0, new CancelAfterFetchStorage(_storage, cts), _executor, _options, null);

        worker.Start(cts.Token, CancellationToken.None);
        await worker.WaitAsync();

        var updated = await _storage.GetJobAsync("shutdown-2");
        Assert.NotNull(updated);
        Assert.Equal(JobState.Enqueued, updated.State);

        var history = await _storage.GetJobHistoryAsync("shutdown-2");
        var processing = history.ToList().FindIndex(e => e.State == JobState.Processing);
        var reEnqueued = history.ToList().FindIndex(e => e.Reason == "Re-enqueued due to server shutdown");
        Assert.True(processing >= 0, "no Processing history entry was written for the claimed job");
        Assert.True(reEnqueued > processing, "the shutdown re-enqueue entry must follow the Processing entry");
    }

    private static JobRecord NewJob(string id, JobState state) =>
        new()
        {
            Id = id,
            JobTypeName = typeof(SlowJob).AssemblyQualifiedName!,
            State = state,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };

    /// <summary>Claims a job through the inner storage, then fires the worker's token, as a shutdown arriving mid-claim would.</summary>
    private sealed class CancelAfterFetchStorage(IJobStorage inner, CancellationTokenSource shutdown) : IJobStorage
    {
        public async Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default)
        {
            var job = await inner.FetchNextJobAsync(serverName, cancellationToken);
            shutdown.Cancel();
            return job;
        }

        public Task<bool> RenewClaimAsync(JobRecord job, DateTime now, CancellationToken cancellationToken = default) =>
            inner.RenewClaimAsync(job, now, cancellationToken);

        public Task<IReadOnlyList<JobRecord>> RequeueAbandonedJobsAsync(
            DateTime abandonedBefore,
            CancellationToken cancellationToken = default
        ) => inner.RequeueAbandonedJobsAsync(abandonedBefore, cancellationToken);

        public Task<bool> TryAdvanceRecurringJobAsync(
            RecurringJobRecord recurringJob,
            DateTime? expectedNextExecutionAt,
            CancellationToken cancellationToken = default
        ) => inner.TryAdvanceRecurringJobAsync(recurringJob, expectedNextExecutionAt, cancellationToken);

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

        public Task<IReadOnlyList<JobRecord>> GetDueScheduledJobsAsync(
            DateTime now,
            CancellationToken cancellationToken = default
        ) => inner.GetDueScheduledJobsAsync(now, cancellationToken);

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

        public Task<RecurringJobRecord?> GetRecurringJobAsync(
            string recurringJobId,
            CancellationToken cancellationToken = default
        ) => inner.GetRecurringJobAsync(recurringJobId, cancellationToken);

        public Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default) =>
            inner.GetAllRecurringJobsAsync(cancellationToken);

        public Task DeleteRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default) =>
            inner.DeleteRecurringJobAsync(recurringJobId, cancellationToken);

        public Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default) =>
            inner.AddHistoryEntryAsync(jobId, entry, cancellationToken);

        public Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(
            string jobId,
            CancellationToken cancellationToken = default
        ) => inner.GetJobHistoryAsync(jobId, cancellationToken);

        public Task<int> PurgeJobsAsync(
            DateTime completedBefore,
            DateTime failedBefore,
            CancellationToken cancellationToken = default
        ) => inner.PurgeJobsAsync(completedBefore, failedBefore, cancellationToken);
    }
}
