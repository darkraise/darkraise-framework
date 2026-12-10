using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs;

public sealed class ContinuationChainTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "darkraise_chain_" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FileJobStorage _storage;
    private readonly JobsOptions _options = new() { MaxRetries = 3, JobTimeout = TimeSpan.FromMinutes(5) };
    private readonly JobsRecordingLogger _logger = new();
    private readonly JobCancellationSignal _signal = new();
    private readonly Gate _gate = new();
    private readonly JobClient _client;

    public ContinuationChainTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _directory });
        _client = new JobClient(_storage, _options, _signal);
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

    public sealed class Gate
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Throws { get; set; }
    }

    public sealed class GatedJob(Gate gate) : IJob
    {
        public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            gate.Started.TrySetResult();
            await gate.Release.Task.WaitAsync(cancellationToken);
            if (gate.Throws)
                throw new InvalidOperationException("Body failed.");
        }
    }

    [JobRetry(1)]
    public sealed class OneShotJob : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Body failed.");
    }

    public sealed class UnregisteredJob : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private JobExecutor Executor(IJobStorage storage)
    {
        var container = new ServiceContainer();
        container.AddSingleton(_gate);
        container.AddJobs().UseStorage(storage).AddJob<GatedJob>().AddJob<OneShotJob>();
        return new JobExecutor(container, storage, _options, _logger, container.GetRequiredService<JobRegistry>(), _signal);
    }

    private static async Task<(string Parent, string C1, string C2)> ChainAsync(JobClient client, Task<string> createParent)
    {
        var parent = await createParent;
        var c1 = await client.ContinueWithAsync<GatedJob>(parent);
        var c2 = await client.ContinueWithAsync<GatedJob>(c1);
        return (parent, c1, c2);
    }

    private Task<(string Parent, string C1, string C2)> ChainAsync(Task<string> createParent) =>
        ChainAsync(_client, createParent);

    private static async Task<JobRecord> FetchAsync(IJobStorage storage, string id)
    {
        var fetched = await storage.FetchNextJobAsync("server");
        Assert.NotNull(fetched);
        Assert.Equal(id, fetched.Id);
        return fetched;
    }

    private async Task<JobRecord> StoredAsync(string id)
    {
        var stored = await _storage.GetJobAsync(id);
        Assert.NotNull(stored);
        return stored;
    }

    private async Task AssertFailedByParentAsync(string id, string parentId)
    {
        var reason = $"Parent job '{parentId}' permanently failed";
        var stored = await StoredAsync(id);
        Assert.Equal(JobState.Failed, stored.State);
        Assert.Equal(reason, stored.LastError);
        var failed = Assert.Single(await _storage.GetJobHistoryAsync(id), entry => entry.State == JobState.Failed);
        Assert.Equal(reason, failed.Reason);
    }

    private async Task AssertChainFailedAsync(string parent, string c1, string c2)
    {
        await AssertFailedByParentAsync(c1, parent);
        await AssertFailedByParentAsync(c2, c1);
        Assert.Empty(await _storage.GetJobsByStateAsync(JobState.AwaitingParent));
    }

    [Theory]
    [InlineData("throws")]
    [InlineData("cancelled")]
    [InlineData("unregistered")]
    public async Task A_parent_that_ends_badly_fails_the_whole_chain(string ending)
    {
        var (parent, c1, c2) = await ChainAsync(
            ending switch
            {
                "throws" => _client.EnqueueAsync<OneShotJob>(),
                "cancelled" => _client.EnqueueAsync<GatedJob>(),
                _ => _client.EnqueueAsync<UnregisteredJob>(),
            }
        );
        var fetched = await FetchAsync(_storage, parent);

        var run = Executor(_storage).ExecuteAsync(fetched, CancellationToken.None);
        if (ending == "cancelled")
        {
            await _gate.Started.Task;
            Assert.True(await _client.CancelAsync(parent));
        }
        await run;

        Assert.Equal(ending == "cancelled" ? JobState.Cancelled : JobState.Failed, (await StoredAsync(parent)).State);
        await AssertChainFailedAsync(parent, c1, c2);
    }

    [Theory]
    [InlineData(JobState.Enqueued)]
    [InlineData(JobState.Scheduled)]
    public async Task Cancelling_a_parent_that_is_not_running_fails_its_chain(JobState parentState)
    {
        var (parent, c1, c2) = await ChainAsync(
            parentState == JobState.Enqueued
                ? _client.EnqueueAsync<GatedJob>()
                : _client.ScheduleAsync<GatedJob>(TimeSpan.FromHours(1))
        );
        Assert.Equal(parentState, (await StoredAsync(parent)).State);

        Assert.True(await _client.CancelAsync(parent));

        Assert.Equal(JobState.Cancelled, (await StoredAsync(parent)).State);
        await AssertChainFailedAsync(parent, c1, c2);
    }

    [Theory]
    [InlineData("Enqueued")]
    [InlineData("Scheduled")]
    [InlineData("Failed with a retry pending")]
    [InlineData("Processing")]
    public async Task Deleting_a_parent_fails_its_chain_in_every_state(string parentState)
    {
        var (parent, c1, c2) = await ChainAsync(
            parentState == "Scheduled" ? _client.ScheduleAsync<GatedJob>(TimeSpan.FromHours(1)) : _client.EnqueueAsync<GatedJob>()
        );
        Task? run = null;
        if (parentState == "Failed with a retry pending")
        {
            _gate.Throws = true;
            _gate.Release.SetResult();
            await Executor(_storage).ExecuteAsync(await FetchAsync(_storage, parent), CancellationToken.None);
            var failed = await StoredAsync(parent);
            Assert.Equal(JobState.Failed, failed.State);
            Assert.NotNull(failed.NextRetryAt);
        }
        else if (parentState == "Processing")
        {
            run = Executor(_storage).ExecuteAsync(await FetchAsync(_storage, parent), CancellationToken.None);
            await _gate.Started.Task;
        }
        Assert.Equal(JobState.AwaitingParent, (await StoredAsync(c1)).State);

        Assert.True(await _client.DeleteAsync(parent));
        if (run is not null)
        {
            _gate.Release.SetResult();
            await run;
        }

        Assert.Equal(JobState.Deleted, (await StoredAsync(parent)).State);
        await AssertChainFailedAsync(parent, c1, c2);
    }

    [Fact]
    public async Task A_continuation_that_left_AwaitingParent_is_not_touched()
    {
        var store = new EnqueueListedContinuationsOnceStorage(_storage);
        var client = new JobClient(store, _options, _signal);
        var (parent, c1, c2) = await ChainAsync(client, client.EnqueueAsync<OneShotJob>());
        store.ParentJobId = parent;

        await Executor(store).ExecuteAsync(await FetchAsync(store, parent), CancellationToken.None);

        Assert.Equal(JobState.Failed, (await StoredAsync(parent)).State);
        Assert.True(store.Moved);
        Assert.Equal(JobState.Enqueued, (await StoredAsync(c1)).State);
        Assert.DoesNotContain(await _storage.GetJobHistoryAsync(c1), entry => entry.State == JobState.Failed);
        Assert.Equal(JobState.AwaitingParent, (await StoredAsync(c2)).State);
    }

    [Fact]
    public async Task Requeueing_a_cancelled_parent_does_not_revive_its_continuations()
    {
        var (parent, c1, c2) = await ChainAsync(_client.EnqueueAsync<GatedJob>());
        Assert.True(await _client.CancelAsync(parent));

        Assert.True(await _client.RequeueAsync(parent));

        Assert.Equal(JobState.Enqueued, (await StoredAsync(parent)).State);
        await AssertFailedByParentAsync(c1, parent);
        await AssertFailedByParentAsync(c2, c1);
    }

    // Forwards everything, the claim methods included. Right after the first listing of ParentJobId's continuations
    // it moves each listed continuation to Enqueued on the inner store, so the copies it returns are stale.
    private sealed class EnqueueListedContinuationsOnceStorage(IJobStorage inner) : IJobStorage
    {
        public string? ParentJobId { get; set; }

        public bool Moved { get; private set; }

        public async Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(
            string parentJobId,
            CancellationToken cancellationToken = default
        )
        {
            var continuations = await inner.GetContinuationsAsync(parentJobId, cancellationToken);
            if (Moved || parentJobId != ParentJobId)
                return continuations;

            Moved = true;
            foreach (var listed in continuations)
            {
                var fresh = await inner.GetJobAsync(listed.Id, cancellationToken);
                Assert.NotNull(fresh);
                fresh.State = JobState.Enqueued;
                Assert.True(await inner.UpdateJobAsync(fresh, JobState.AwaitingParent, cancellationToken));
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
