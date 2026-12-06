using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Cron;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Server;

public sealed class RecurringJobSchedulerTests : IDisposable
{
    private const string RecurringId = "every-minute";
    private static readonly DateTime Due = new(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = Due.AddSeconds(1);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise_recurring_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly FileJobStorage _storage;
    private readonly FileJobStorage _secondStorage;
    private readonly JobsOptions _options = new();
    private readonly JobRegistry _registry;
    private readonly ServiceContainer _container = new();

    public RecurringJobSchedulerTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _directory });
        _secondStorage = new FileJobStorage(new FileStorageOptions { Directory = _directory });
        _container.AddJobs().UseStorage(_storage).AddJob<NoopJob>();
        _registry = _container.GetRequiredService<JobRegistry>();
    }

    public void Dispose()
    {
        _storage.Dispose();
        _secondStorage.Dispose();
        try
        {
            Directory.Delete(_directory, true);
        }
        catch { }
    }

    public sealed class NoopJob : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task Two_schedulers_fire_a_due_occurrence_once()
    {
        await AddDueRecurringJobAsync();
        var scheduler2 = Scheduler(_secondStorage);
        var interleaving = new InterleavingStorage(
            _storage,
            nameof(IJobStorage.GetAllRecurringJobsAsync),
            () => scheduler2.RunOnceAsync(Now, default)
        );

        await Scheduler(interleaving).RunOnceAsync(Now, default);

        Assert.True(interleaving.CallbackRan);
        Assert.Single(await RecurringJobsAsync());
        var stored = await _storage.GetRecurringJobAsync(RecurringId);
        Assert.NotNull(stored);
        Assert.Equal(NextAfter(Now), stored.NextExecutionAt);
    }

    [Fact]
    public async Task A_recurring_job_removed_before_the_advance_stays_removed()
    {
        await AddDueRecurringJobAsync();
        var client = new JobClient(_secondStorage, _options, null, _registry);
        var interleaving = new InterleavingStorage(
            _storage,
            nameof(IJobStorage.GetAllRecurringJobsAsync),
            () => client.RemoveRecurringAsync(RecurringId)
        );

        await Scheduler(interleaving).RunOnceAsync(Now, default);

        Assert.True(interleaving.CallbackRan);
        Assert.Null(await _storage.GetRecurringJobAsync(RecurringId));
        Assert.Empty(await RecurringJobsAsync());
    }

    [Fact]
    public async Task A_trigger_that_read_before_the_advance_keeps_it()
    {
        await AddDueRecurringJobAsync();
        var scheduler = Scheduler(_secondStorage);
        var interleaving = new InterleavingStorage(
            _storage,
            nameof(IJobStorage.GetRecurringJobAsync),
            () => scheduler.RunOnceAsync(Now, default)
        );

        var triggeredId = await new JobClient(interleaving, _options, null, _registry).TriggerRecurringAsync(RecurringId);

        Assert.True(interleaving.CallbackRan);
        var stored = await _storage.GetRecurringJobAsync(RecurringId);
        Assert.NotNull(stored);
        Assert.Equal(NextAfter(Now), stored.NextExecutionAt);
        Assert.Equal(triggeredId, stored.LastJobId);

        await scheduler.RunOnceAsync(Now, default);

        var jobs = await RecurringJobsAsync();
        Assert.Equal(2, jobs.Count);
        Assert.Contains(jobs, j => j.Id == triggeredId);
    }

    [Fact]
    public async Task A_trigger_whose_recurring_job_is_removed_stops()
    {
        await AddDueRecurringJobAsync();
        var interleaving = new InterleavingStorage(
            _storage,
            nameof(IJobStorage.GetRecurringJobAsync),
            () => _secondStorage.DeleteRecurringJobAsync(RecurringId)
        );

        var triggeredId = await new JobClient(interleaving, _options, null, _registry)
            .TriggerRecurringAsync(RecurringId)
            .WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(interleaving.CallbackRan);
        Assert.Null(await _storage.GetRecurringJobAsync(RecurringId));
        Assert.Equal(triggeredId, Assert.Single(await RecurringJobsAsync()).Id);
    }

    [Fact]
    public async Task A_trigger_does_not_move_LastExecutedAt_back()
    {
        await AddDueRecurringJobAsync();
        var schedulerNow = DateTime.UtcNow.AddHours(1);
        var scheduler = Scheduler(_secondStorage);
        var interleaving = new InterleavingStorage(
            _storage,
            nameof(IJobStorage.GetRecurringJobAsync),
            () => scheduler.RunOnceAsync(schedulerNow, default)
        );

        var triggeredId = await new JobClient(interleaving, _options, null, _registry).TriggerRecurringAsync(RecurringId);

        Assert.True(interleaving.CallbackRan);
        var stored = await _storage.GetRecurringJobAsync(RecurringId);
        Assert.NotNull(stored);
        Assert.Equal(schedulerNow, stored.LastExecutedAt);
        var schedulerJob = Assert.Single(await RecurringJobsAsync(), j => j.Id != triggeredId);
        Assert.Equal(schedulerJob.Id, stored.LastJobId);
        Assert.Equal(NextAfter(schedulerNow), stored.NextExecutionAt);
    }

    [Theory]
    [InlineData("moved")]
    [InlineData("gone")]
    public async Task TryAdvance_is_refused_when_the_record_moved_or_is_gone(string row)
    {
        await AddDueRecurringJobAsync();
        var stale = await _storage.GetRecurringJobAsync(RecurringId);
        Assert.NotNull(stale);
        var moved = Due.AddMinutes(5);
        if (row == "moved")
        {
            var other = await _secondStorage.GetRecurringJobAsync(RecurringId);
            Assert.NotNull(other);
            other.NextExecutionAt = moved;
            await _secondStorage.UpsertRecurringJobAsync(other);
        }
        else
        {
            await _secondStorage.DeleteRecurringJobAsync(RecurringId);
        }

        stale.NextExecutionAt = Due.AddMinutes(1);
        stale.LastJobId = "stale";

        Assert.False(await _storage.TryAdvanceRecurringJobAsync(stale, Due));

        var stored = await _storage.GetRecurringJobAsync(RecurringId);
        if (row == "gone")
        {
            Assert.Null(stored);
            return;
        }

        Assert.NotNull(stored);
        Assert.Equal(moved, stored.NextExecutionAt);
        Assert.Null(stored.LastJobId);

        Assert.True(await _storage.TryAdvanceRecurringJobAsync(stale, moved));
        stored = await _storage.GetRecurringJobAsync(RecurringId);
        Assert.NotNull(stored);
        Assert.Equal(Due.AddMinutes(1), stored.NextExecutionAt);
        Assert.Equal("stale", stored.LastJobId);
    }

    [Fact]
    public async Task A_store_with_default_methods_still_fires_and_completes()
    {
        await AddDueRecurringJobAsync();
        var defaults = new DefaultsOnlyStorage(_storage);

        await Scheduler(defaults).RunOnceAsync(Now, default);

        var job = Assert.Single(await RecurringJobsAsync());
        var stored = await _storage.GetRecurringJobAsync(RecurringId);
        Assert.NotNull(stored);
        Assert.Equal(NextAfter(Now), stored.NextExecutionAt);

        var fetched = await defaults.FetchNextJobAsync("server");
        Assert.NotNull(fetched);
        Assert.Equal(job.Id, fetched.Id);
        var executor = new JobExecutor(_container, defaults, _options, null, _registry);
        await executor.ExecuteAsync(fetched, CancellationToken.None);

        var finished = await _storage.GetJobAsync(job.Id);
        Assert.NotNull(finished);
        Assert.Equal(JobState.Succeeded, finished.State);
    }

    private RecurringJobScheduler Scheduler(IJobStorage storage) => new(storage, _options, null, _registry);

    private static DateTime? NextAfter(DateTime now) =>
        CronExpression.Parse(CronExpression.Predefined.EveryMinute).GetNextOccurrence(now);

    private async Task AddDueRecurringJobAsync()
    {
        await new JobClient(_storage, _options, null, _registry).AddRecurringAsync<NoopJob>(
            RecurringId,
            CronExpression.Predefined.EveryMinute
        );
        var recurring = await _storage.GetRecurringJobAsync(RecurringId);
        Assert.NotNull(recurring);
        recurring.NextExecutionAt = Due;
        await _storage.UpsertRecurringJobAsync(recurring);
    }

    private async Task<List<JobRecord>> RecurringJobsAsync()
    {
        var jobs = new List<JobRecord>();
        foreach (var state in Enum.GetValues<JobState>())
            jobs.AddRange(await _storage.GetJobsByStateAsync(state, 0, int.MaxValue));
        return jobs.Where(j => j.RecurringJobId == RecurringId).ToList();
    }

    // Forwards every member, C5's three included, and runs the callback once, right after the named method returned.
    private sealed class InterleavingStorage(IJobStorage inner, string method, Func<Task> callback) : IJobStorage
    {
        private int _ran;

        public bool CallbackRan => Volatile.Read(ref _ran) == 1;

        private async Task<T> AfterAsync<T>(string name, Task<T> call)
        {
            var result = await call;
            if (name == method && Interlocked.Exchange(ref _ran, 1) == 0)
                await callback();
            return result;
        }

        public Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default) =>
            AfterAsync(nameof(GetAllRecurringJobsAsync), inner.GetAllRecurringJobsAsync(cancellationToken));

        public Task<RecurringJobRecord?> GetRecurringJobAsync(
            string recurringJobId,
            CancellationToken cancellationToken = default
        ) => AfterAsync(nameof(GetRecurringJobAsync), inner.GetRecurringJobAsync(recurringJobId, cancellationToken));

        public Task<bool> TryAdvanceRecurringJobAsync(
            RecurringJobRecord recurringJob,
            DateTime? expectedNextExecutionAt,
            CancellationToken cancellationToken = default
        ) => inner.TryAdvanceRecurringJobAsync(recurringJob, expectedNextExecutionAt, cancellationToken);

        public Task<bool> RenewClaimAsync(JobRecord job, DateTime now, CancellationToken cancellationToken = default) =>
            inner.RenewClaimAsync(job, now, cancellationToken);

        public Task<IReadOnlyList<JobRecord>> RequeueAbandonedJobsAsync(
            DateTime abandonedBefore,
            CancellationToken cancellationToken = default
        ) => inner.RequeueAbandonedJobsAsync(abandonedBefore, cancellationToken);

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
