using System.Diagnostics;
using Darkraise.Jobs;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Server;

public class MaintenanceTaskTests : IDisposable
{
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "darkraise_maint_" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FileJobStorage _storage;
    private readonly ManualClock _clock = new();
    private readonly FileJobStorage _clockedStorage;

    public MaintenanceTaskTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _testDir });
        _clockedStorage = new FileJobStorage(new FileStorageOptions { Directory = _testDir }, null, _clock);
    }

    public void Dispose()
    {
        _storage.Dispose();
        _clockedStorage.Dispose();
        if (Directory.Exists(_testDir))
        {
            try
            {
                Directory.Delete(_testDir, true);
            }
            catch { }
        }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void AbandonedJobSweepInterval_DefaultsToOneMinute()
    {
        // The sweep used to ride on the hourly purge, so a crash could leave a job claimed for
        // up to two hours. Recovery latency is now bounded by this interval alone.
        Assert.Equal(TimeSpan.FromMinutes(1), new JobsOptions().AbandonedJobSweepInterval);
    }

    [Fact]
    public async Task SweepAbandonedJobsAsync_ReEnqueuesAJobStuckInProcessing()
    {
        var options = new JobsOptions { AbandonedJobTimeout = TimeSpan.FromSeconds(1) };
        var task = new MaintenanceTask(_storage, options, null);
        var job = new JobRecord
        {
            Id = "abandoned",
            JobTypeName = "T",
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow.AddMinutes(-10),
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            ServerName = "dead-server",
        };
        await _storage.CreateJobAsync(job);

        await task.SweepAbandonedJobsAsync(DateTime.UtcNow, CancellationToken.None);

        var stored = await _storage.GetJobAsync("abandoned");
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.StartedAt);
        Assert.Null(stored.ServerName);
    }

    [Fact]
    public async Task SweepAbandonedJobsAsync_LeavesARecentlyStartedJobAlone()
    {
        var options = new JobsOptions { AbandonedJobTimeout = TimeSpan.FromHours(1) };
        var task = new MaintenanceTask(_storage, options, null);
        var job = new JobRecord
        {
            Id = "healthy",
            JobTypeName = "T",
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            StartedAt = DateTime.UtcNow,
            ServerName = "live-server",
        };
        await _storage.CreateJobAsync(job);

        await task.SweepAbandonedJobsAsync(DateTime.UtcNow, CancellationToken.None);

        var stored = await _storage.GetJobAsync("healthy");
        Assert.Equal(JobState.Processing, stored!.State);
    }

    [Fact]
    public async Task SweepAbandonedJobsAsync_ClearsTheCancellationMarkerWhenItReclaimsAJob()
    {
        // A job whose cancellation was requested, and whose server then died, must not be
        // re-enqueued still carrying the request: it would run to completion elsewhere and be
        // recorded Succeeded, after CancelAsync had already returned true to the caller.
        // Reclaiming it means the cancellation never took effect, so the marker goes with it.
        var options = new JobsOptions { AbandonedJobTimeout = TimeSpan.FromSeconds(1) };
        var task = new MaintenanceTask(_storage, options, null);
        var job = new JobRecord
        {
            Id = "abandoned-cancelling",
            JobTypeName = "T",
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow.AddMinutes(-10),
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            ServerName = "dead-server",
            CancellationRequestedAt = DateTime.UtcNow.AddMinutes(-9),
        };
        await _storage.CreateJobAsync(job);

        await task.SweepAbandonedJobsAsync(DateTime.UtcNow, CancellationToken.None);

        var stored = await _storage.GetJobAsync("abandoned-cancelling");
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.CancellationRequestedAt);
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private MaintenanceTask Sweeper(IJobStorage storage) =>
        new(storage, new JobsOptions { AbandonedJobTimeout = TimeSpan.FromHours(1) }, null, _clock);

    private async Task<JobRecord> FetchAsync(string id)
    {
        await _clockedStorage.CreateJobAsync(
            new JobRecord
            {
                Id = id,
                JobTypeName = "T",
                State = JobState.Enqueued,
                CreatedAt = Now,
            }
        );
        var fetched = await _clockedStorage.FetchNextJobAsync("server");
        Assert.NotNull(fetched);
        Assert.Equal(id, fetched.Id);
        return fetched;
    }

    [Fact]
    public async Task Sweep_keeps_a_job_renewed_within_the_timeout()
    {
        var fetched = await FetchAsync("renewed");
        _clock.Advance(TimeSpan.FromHours(10) - TimeSpan.FromMinutes(1));
        Assert.True(await _clockedStorage.RenewClaimAsync(fetched, Now));
        _clock.Advance(TimeSpan.FromMinutes(1));

        await Sweeper(_clockedStorage).SweepAbandonedJobsAsync(Now, CancellationToken.None);

        var stored = await _clockedStorage.GetJobAsync("renewed");
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Empty(await _clockedStorage.GetJobHistoryAsync("renewed"));
    }

    [Fact]
    public async Task Sweep_requeues_a_job_whose_heartbeat_is_older_than_the_timeout()
    {
        await FetchAsync("stale");
        _clock.Advance(TimeSpan.FromHours(2));

        await Sweeper(_clockedStorage).SweepAbandonedJobsAsync(Now, CancellationToken.None);

        var stored = await _clockedStorage.GetJobAsync("stale");
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.ClaimId);
        Assert.Null(stored.HeartbeatAt);
        var entry = Assert.Single(await _clockedStorage.GetJobHistoryAsync("stale"));
        Assert.Equal(JobState.Enqueued, entry.State);
        Assert.Equal("Re-enqueued after being abandoned in Processing", entry.Reason);
    }

    [Fact]
    public async Task An_infinite_timeout_sweeps_nothing()
    {
        var fetched = await FetchAsync("claimed");
        _clock.Advance(TimeSpan.FromHours(1));
        var options = new JobsOptions { AbandonedJobTimeout = Timeout.InfiniteTimeSpan };

        await new MaintenanceTask(_clockedStorage, options, null, _clock).SweepAbandonedJobsAsync(Now, CancellationToken.None);

        var stored = await _clockedStorage.GetJobAsync("claimed");
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Equal(fetched.ClaimId, stored.ClaimId);
        Assert.NotNull(stored.ClaimId);
    }

    [Fact]
    public async Task A_maximal_timeout_calls_no_store_method()
    {
        var probe = new RenewalProbeStorage(_clockedStorage);
        var options = new JobsOptions { AbandonedJobTimeout = TimeSpan.MaxValue };

        await new MaintenanceTask(probe, options, null, _clock).SweepAbandonedJobsAsync(Now, CancellationToken.None);

        Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public async Task Infinite_intervals_run_no_maintenance()
    {
        var shortInterval = TimeSpan.FromMilliseconds(1);
        var control = new RenewalProbeStorage(_clockedStorage);
        await RunMaintenanceAsync(control, shortInterval, () => control.Calls > 0);
        Assert.True(control.Calls > 0);

        var probe = new RenewalProbeStorage(_clockedStorage);
        var observed = Stopwatch.StartNew();
        await RunMaintenanceAsync(probe, Timeout.InfiniteTimeSpan, () => observed.Elapsed >= TimeSpan.FromMilliseconds(200));

        Assert.Equal(0, probe.Calls);
    }

    // Runs both maintenance loops at one interval until the condition holds (at most 30 seconds), then stops them.
    private async Task RunMaintenanceAsync(RenewalProbeStorage probe, TimeSpan interval, Func<bool> until)
    {
        var options = new JobsOptions { MaintenanceInterval = interval, AbandonedJobSweepInterval = interval };
        var task = new MaintenanceTask(probe, options, null, _clock);
        using var cts = new CancellationTokenSource();

        task.Start(cts.Token);
        var waited = Stopwatch.StartNew();
        while (!until() && waited.Elapsed < TimeSpan.FromSeconds(30))
            await Task.Delay(1);
        await cts.CancelAsync();
        await task.WaitAsync();
    }

    [Fact]
    public async Task Sweep_writes_each_history_entry_on_its_own()
    {
        await FetchAsync("one");
        await FetchAsync("two");
        _clock.Advance(TimeSpan.FromHours(2));
        var storage = new FirstHistoryWriteFailsStorage(_clockedStorage);

        await Sweeper(storage).SweepAbandonedJobsAsync(Now, CancellationToken.None);

        Assert.NotNull(storage.FailedJobId);
        var other = storage.FailedJobId == "one" ? "two" : "one";
        Assert.Equal(JobState.Enqueued, (await _clockedStorage.GetJobAsync("one"))!.State);
        Assert.Equal(JobState.Enqueued, (await _clockedStorage.GetJobAsync("two"))!.State);
        Assert.Empty(await _clockedStorage.GetJobHistoryAsync(storage.FailedJobId));
        Assert.Single(await _clockedStorage.GetJobHistoryAsync(other));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Sweep_over_a_store_with_default_methods_requeues_by_StartedAt(bool claimed)
    {
        IJobStorage storage = new DefaultsOnlyStorage(_clockedStorage);
        if (claimed)
        {
            var fetched = await FetchAsync("job");
            Assert.NotNull(fetched.ClaimId);
            _clock.Advance(TimeSpan.FromHours(2));
        }
        else
        {
            _clock.Advance(TimeSpan.FromHours(2));
            await _clockedStorage.CreateJobAsync(
                new JobRecord
                {
                    Id = "job",
                    JobTypeName = "T",
                    State = JobState.Processing,
                    CreatedAt = Now.AddHours(-2),
                    StartedAt = Now.AddHours(-2),
                    ServerName = "dead-server",
                }
            );
        }

        await Sweeper(storage).SweepAbandonedJobsAsync(Now, CancellationToken.None);

        var stored = await _clockedStorage.GetJobAsync("job");
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.ClaimId);
        Assert.Null(stored.HeartbeatAt);
        Assert.Single(await _clockedStorage.GetJobHistoryAsync("job"));
        Assert.True(await storage.RenewClaimAsync(stored, Now));
    }

    // Forwards everything, the claim methods included, and fails the first history write it sees.
    private sealed class FirstHistoryWriteFailsStorage(IJobStorage inner) : IJobStorage
    {
        private int _historyWrites;

        public string? FailedJobId { get; private set; }

        public Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _historyWrites) == 1)
            {
                FailedJobId = jobId;
                throw new IOException("History write failed.");
            }
            return inner.AddHistoryEntryAsync(jobId, entry, cancellationToken);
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
