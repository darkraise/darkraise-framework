using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Server;

public sealed class JobExecutorClaimTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise_executor_claim_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly ManualClock _clock = new();
    private readonly FileJobStorage _storage;
    private readonly JobsOptions _options = new() { MaxRetries = 3, JobTimeout = TimeSpan.FromMinutes(5) };
    private readonly JobsRecordingLogger _logger = new();
    private readonly JobCancellationSignal _signal = new();
    private readonly Gate _gate = new();
    private readonly JobClient _client;

    public JobExecutorClaimTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _directory }, null, _clock);
        _client = new JobClient(_storage, _options);
    }

    public void Dispose()
    {
        _storage.Dispose();
        try
        {
            Directory.Delete(_directory, true);
        }
        catch { }
    }

    public enum Ending
    {
        Return,
        Throw,
    }

    public sealed class Gate
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Ending Ending { get; set; }
    }

    public sealed class GatedJob(Gate gate) : IJob
    {
        public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            gate.Started.TrySetResult();
            await gate.Release.Task.WaitAsync(cancellationToken);
            if (gate.Ending == Ending.Throw)
                throw new InvalidOperationException("Body failed.");
        }
    }

    private JobExecutor Executor(IJobStorage storage)
    {
        var container = new ServiceContainer();
        container.AddSingleton(_gate);
        container.AddJobs().UseStorage(storage).AddJob<GatedJob>();
        return new JobExecutor(container, storage, _options, _logger, container.GetRequiredService<JobRegistry>(), _signal);
    }

    private async Task<(JobRecord Parent, string ContinuationId)> FetchParentAsync()
    {
        var parentId = await _client.EnqueueAsync<GatedJob>();
        var continuationId = await _client.ContinueWithAsync<GatedJob>(parentId);
        var parent = await _storage.FetchNextJobAsync("server");
        Assert.NotNull(parent);
        Assert.Equal(parentId, parent.Id);
        return (parent, continuationId);
    }

    private async Task<JobRecord> SecondClaimAsync(string id)
    {
        Assert.Single(await _storage.RequeueAbandonedJobsAsync(DateTime.MaxValue));
        var second = await _storage.FetchNextJobAsync("server-2");
        Assert.NotNull(second);
        Assert.Equal(id, second.Id);
        return second;
    }

    private async Task<JobState> StateOfAsync(string id) => (await _storage.GetJobAsync(id))!.State;

    private async Task<IReadOnlyList<JobHistoryEntry>> HistoryAsync(string id) => await _storage.GetJobHistoryAsync(id);

    [Fact]
    public async Task A_stale_success_changes_nothing()
    {
        var (parent, continuationId) = await FetchParentAsync();
        var run = Executor(_storage).ExecuteAsync(parent, CancellationToken.None);
        await _gate.Started.Task;
        var second = await SecondClaimAsync(parent.Id);

        _gate.Release.SetResult();
        await run;

        var stored = await _storage.GetJobAsync(parent.Id);
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Equal(second.ClaimId, stored.ClaimId);
        Assert.Equal("server-2", stored.ServerName);
        Assert.DoesNotContain(await HistoryAsync(parent.Id), entry => entry.State == JobState.Succeeded);
        Assert.Equal(JobState.AwaitingParent, await StateOfAsync(continuationId));
        var refused = $"Job {parent.Id}: the store refused the transition to Succeeded; another party owns the job.";
        Assert.Single(_logger.Warnings, warning => warning == refused);
    }

    [Theory]
    [InlineData("throws")]
    [InlineData("cancelled")]
    public async Task A_stale_failure_or_cancellation_changes_nothing(string ending)
    {
        _gate.Ending = Ending.Throw;
        var (parent, continuationId) = await FetchParentAsync();
        var run = Executor(_storage).ExecuteAsync(parent, CancellationToken.None);
        await _gate.Started.Task;
        await SecondClaimAsync(parent.Id);

        if (ending == "throws")
            _gate.Release.SetResult();
        else
            Assert.True(_signal.TryCancel(parent.Id));
        await run;

        var stored = await _storage.GetJobAsync(parent.Id);
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Equal(0, stored.RetryCount);
        Assert.DoesNotContain(await HistoryAsync(parent.Id), entry => entry.State is JobState.Failed or JobState.Cancelled);
        Assert.Equal(JobState.AwaitingParent, await StateOfAsync(continuationId));
    }

    [Fact]
    public async Task A_stale_unregistered_job_changes_nothing()
    {
        var (parent, continuationId) = await FetchParentAsync();
        parent.JobTypeName = "Darkraise.Tests.Jobs.NotRegistered";
        await SecondClaimAsync(parent.Id);

        await Executor(_storage).ExecuteAsync(parent, CancellationToken.None);

        var stored = await _storage.GetJobAsync(parent.Id);
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.DoesNotContain(await HistoryAsync(parent.Id), entry => entry.State == JobState.Failed);
        Assert.Equal(JobState.AwaitingParent, await StateOfAsync(continuationId));
    }

    [Fact]
    public async Task A_job_deleted_while_it_ran_stays_deleted()
    {
        var (parent, continuationId) = await FetchParentAsync();
        var run = Executor(_storage).ExecuteAsync(parent, CancellationToken.None);
        await _gate.Started.Task;
        Assert.True(await _client.DeleteAsync(parent.Id));

        _gate.Release.SetResult();
        await run;

        Assert.Equal(JobState.Deleted, await StateOfAsync(parent.Id));
        Assert.DoesNotContain(await HistoryAsync(parent.Id), entry => entry.State == JobState.Succeeded);
        Assert.NotEqual(JobState.Enqueued, await StateOfAsync(continuationId));
    }

    [Fact]
    public async Task A_refused_shutdown_requeue_writes_no_history()
    {
        var (parent, _) = await FetchParentAsync();
        using var shutdown = new CancellationTokenSource();
        var run = Executor(_storage).ExecuteAsync(parent, shutdown.Token);
        await _gate.Started.Task;
        Assert.True(await _client.DeleteAsync(parent.Id));

        await shutdown.CancelAsync();
        await run;

        Assert.Equal(JobState.Deleted, await StateOfAsync(parent.Id));
        Assert.DoesNotContain(await HistoryAsync(parent.Id), entry => entry.Reason == "Re-enqueued due to server shutdown");
    }

    [Fact]
    public async Task A_continuation_cancelled_meanwhile_stays_cancelled()
    {
        var (parent, continuationId) = await FetchParentAsync();
        _gate.Release.SetResult();

        await Executor(new CancelListedContinuationsStorage(_storage)).ExecuteAsync(parent, CancellationToken.None);

        Assert.Equal(JobState.Succeeded, await StateOfAsync(parent.Id));
        Assert.Equal(JobState.Cancelled, await StateOfAsync(continuationId));
        Assert.DoesNotContain(await HistoryAsync(continuationId), entry => entry.Reason == $"Parent job '{parent.Id}' succeeded");
    }

    // Forwards everything, the claim methods included, and cancels each continuation right after it was listed.
    private sealed class CancelListedContinuationsStorage(IJobStorage inner) : IJobStorage
    {
        public async Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(
            string parentJobId,
            CancellationToken cancellationToken = default
        )
        {
            var continuations = await inner.GetContinuationsAsync(parentJobId, cancellationToken);
            var client = new JobClient(inner, new JobsOptions());
            foreach (var continuation in continuations)
            {
                Assert.True(await client.CancelAsync(continuation.Id, cancellationToken));
            }
            return continuations;
        }

        public Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default) =>
            inner.AddHistoryEntryAsync(jobId, entry, cancellationToken);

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

        public Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default) =>
            inner.FetchNextJobAsync(serverName, cancellationToken);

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
