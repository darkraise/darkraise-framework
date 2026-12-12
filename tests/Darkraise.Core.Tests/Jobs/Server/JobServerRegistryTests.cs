using System.Collections.Concurrent;
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Tests.Jobs.Server;

public sealed class JobServerRegistryTests : IDisposable
{
    private const string GoneJob = "Gone.Job, Gone";
    private const string GoneOther = "Gone.Other, Gone";
    private const string GoneDone = "Gone.Done, Gone";

    public sealed class RunLog
    {
        public TaskCompletionSource Ran { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [JobRetry(7)]
    public sealed class RanJob(RunLog log) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            log.Ran.TrySetResult();
            return Task.CompletedTask;
        }
    }

    private readonly string _testDir = Path.Combine(
        Path.GetTempPath(),
        "darkraise_server_registry_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly RecordingLogger _logger = new();
    private readonly RunLog _runLog = new();
    private readonly JobsOptions _options = new()
    {
        WorkerCount = 1,
        PollingInterval = TimeSpan.FromMilliseconds(50),
        SchedulePollingInterval = TimeSpan.FromMilliseconds(20),
    };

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

    private static string Unregistered(string name) => $"Cannot resolve job type: {name}; register it with AddJob";

    private ProbeStorage Storage() => new(new FileJobStorage(new FileStorageOptions { Directory = _testDir }));

    private JobRegistry Registry()
    {
        var container = new ServiceContainer();
        container.AddSingleton(_runLog);
        container.AddJobs().AddJob<RanJob>();
        return container.GetRequiredService<JobRegistry>();
    }

    private JobServer Server(ProbeStorage storage)
    {
        var container = new ServiceContainer();
        container.AddSingleton(_runLog);
        container.AddJobs().AddJob<RanJob>();
        return new JobServer(storage, container, _options, _logger, null, container.GetRequiredService<JobRegistry>());
    }

    private static Task StoreAsync(
        IJobStorage storage,
        string id,
        string jobName,
        JobState state,
        DateTime? nextRetryAt = null,
        DateTime? createdAt = null
    ) =>
        storage.CreateJobAsync(
            new JobRecord
            {
                Id = id,
                JobTypeName = jobName,
                State = state,
                CreatedAt = createdAt ?? DateTime.UtcNow,
                ScheduledAt = state == JobState.Scheduled ? DateTime.UtcNow.AddHours(1) : null,
                ParentJobId = state == JobState.AwaitingParent ? "parent" : null,
                MaxRetries = 3,
                NextRetryAt = nextRetryAt,
            }
        );

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"{what} did not happen within 5 seconds");
            await Task.Delay(TimeSpan.FromMilliseconds(20));
        }
    }

    [Fact]
    public async Task Start_logs_each_unregistered_stored_name_once()
    {
        var storage = Storage();
        storage.ClaimNothing = true;
        await StoreAsync(storage, "a", GoneJob, JobState.Enqueued);
        await StoreAsync(storage, "b", GoneJob, JobState.Enqueued);
        await StoreAsync(storage, "c", GoneJob, JobState.Failed, DateTime.UtcNow.AddHours(1));
        await StoreAsync(storage, "d", GoneDone, JobState.Failed);
        await storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "other",
                JobTypeName = GoneOther,
                CronExpression = "0 0 * * *",
                NextExecutionAt = DateTime.UtcNow.AddHours(1),
            }
        );

        await using (var server = Server(storage))
        {
            await server.StartAsync();
            await WaitUntilAsync(
                () =>
                    _logger.Errors.Any(e => e.Contains(GoneOther)) && _logger.Errors.Any(e => e.Contains(Unregistered(GoneJob))),
                "the start scan's Errors"
            );
        }

        Assert.Single(_logger.Errors, e => e.Contains(Unregistered(GoneJob)));
        Assert.Single(_logger.Errors, e => e.Contains(GoneOther));
        Assert.DoesNotContain(_logger.Errors, e => e.Contains(GoneDone));
    }

    [Theory]
    [InlineData(JobState.Enqueued)]
    [InlineData(JobState.Scheduled)]
    [InlineData(JobState.AwaitingParent)]
    [InlineData(JobState.Failed)]
    public async Task Start_reports_an_unregistered_job_in_each_scanned_state(JobState state)
    {
        var storage = Storage();
        storage.ClaimNothing = true;
        await StoreAsync(storage, "a", GoneJob, state, state == JobState.Failed ? DateTime.UtcNow.AddHours(1) : null);

        await using var server = Server(storage);
        await server.StartAsync();
        await WaitUntilAsync(() => _logger.Errors.Any(e => e.Contains(Unregistered(GoneJob))), $"the Error for a {state} job");
    }

    [Fact]
    public async Task Start_scan_reads_past_the_first_page()
    {
        var storage = Storage();
        storage.ClaimNothing = true;
        var now = DateTime.UtcNow;
        string registered = JobTypeResolver.GetTypeName<RanJob>();
        for (var i = 0; i < 200; i++)
        {
            await StoreAsync(storage, $"r{i}", registered, JobState.Enqueued, createdAt: now);
        }

        // The store pages newest first, so the oldest record is the only one on the second page.
        await StoreAsync(storage, "oldest", GoneJob, JobState.Enqueued, createdAt: now.AddHours(-1));

        await using var server = Server(storage);
        await server.StartAsync();
        await WaitUntilAsync(() => _logger.Errors.Any(e => e.Contains(Unregistered(GoneJob))), "the second page's Error");
    }

    [Fact]
    public async Task Start_does_not_wait_for_the_scan()
    {
        var storage = Storage();
        storage.ClaimNothing = true;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        storage.Gate = gate.Task;
        await StoreAsync(storage, "a", GoneJob, JobState.Enqueued);

        // Declared outside the try so the finally releases the gate before the server's disposal,
        // which awaits the gated scan.
        await using var server = Server(storage);
        try
        {
            await server.StartAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(TimeSpan.FromMilliseconds(200));
            bool loggedBeforeTheScanRan = _logger.Errors.Any(e => e.Contains(GoneJob));

            gate.SetResult();
            Assert.False(loggedBeforeTheScanRan, "the scan's Error was logged before its storage call returned");
            await WaitUntilAsync(() => _logger.Errors.Any(e => e.Contains(Unregistered(GoneJob))), "the scan's Error");
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    [Fact]
    public async Task Scan_storage_error_is_logged_and_the_server_runs()
    {
        var storage = Storage();
        storage.ScanError = new IOException("store offline");

        await using var server = Server(storage);
        await server.StartAsync();
        await WaitUntilAsync(
            () => _logger.Errors.Any(e => e == "Unregistered job scan failed: store offline"),
            "the scan's storage Error"
        );

        var id = await new JobClient(storage, _options, null, Registry()).EnqueueAsync<RanJob>();
        await _runLog.Ran.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while ((await storage.GetJobAsync(id))?.State != JobState.Succeeded)
        {
            Assert.True(DateTime.UtcNow < deadline, $"job {id} did not succeed within 5 seconds");
            await Task.Delay(TimeSpan.FromMilliseconds(20));
        }
    }

    [Fact]
    public async Task Scheduler_logs_once_and_does_not_enqueue()
    {
        var storage = Storage();
        await storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "gone",
                JobTypeName = GoneJob,
                CronExpression = "* * * * *",
                NextExecutionAt = DateTime.UtcNow.AddMinutes(-1),
            }
        );

        var scheduler = new RecurringJobScheduler(storage, _options, _logger, Registry());
        using (var cts = new CancellationTokenSource())
        {
            scheduler.Start(cts.Token);
            await WaitUntilAsync(() => storage.RecurringReads >= 3, "two scheduler passes");
            await cts.CancelAsync();
            await scheduler.WaitAsync();
        }

        Assert.Equal([Unregistered(GoneJob)], _logger.Errors);
        Assert.Empty(await storage.GetJobsByStateAsync(JobState.Enqueued));
    }

    [Fact]
    public async Task Scheduler_enqueues_a_registered_recurring_job_with_its_attributes()
    {
        var storage = Storage();
        await storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "ran",
                JobTypeName = JobTypeResolver.GetTypeName<RanJob>(),
                CronExpression = "* * * * *",
                NextExecutionAt = DateTime.UtcNow.AddMinutes(-1),
            }
        );

        var scheduler = new RecurringJobScheduler(storage, _options, _logger, Registry());
        using (var cts = new CancellationTokenSource())
        {
            scheduler.Start(cts.Token);
            await WaitUntilAsync(() => storage.RecurringReads >= 2, "one scheduler pass");
            await cts.CancelAsync();
            await scheduler.WaitAsync();
        }

        var job = Assert.Single(await storage.GetJobsByStateAsync(JobState.Enqueued));
        Assert.Equal("ran", job.RecurringJobId);
        Assert.Equal(7, job.MaxRetries);
        Assert.Empty(_logger.Errors);
    }

    [Fact]
    public async Task Trigger_of_an_unregistered_recurring_job_throws()
    {
        var storage = Storage();
        await storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "gone",
                JobTypeName = GoneJob,
                CronExpression = "0 0 * * *",
            }
        );
        var client = new JobClient(storage, _options, null, Registry());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.TriggerRecurringAsync("gone"));

        Assert.Equal(Unregistered(GoneJob), ex.Message);
        Assert.Empty(await storage.GetJobsByStateAsync(JobState.Enqueued));
    }

    [Fact]
    public async Task Trigger_of_a_registered_recurring_job_enqueues_it_with_its_attributes()
    {
        var storage = Storage();
        await storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "ran",
                JobTypeName = JobTypeResolver.GetTypeName<RanJob>(),
                CronExpression = "0 0 * * *",
            }
        );
        var client = new JobClient(storage, _options, null, Registry());

        var id = await client.TriggerRecurringAsync("ran");

        var job = await storage.GetJobAsync(id);
        Assert.NotNull(job);
        Assert.Equal(JobState.Enqueued, job.State);
        Assert.Equal(7, job.MaxRetries);
    }

    [Fact]
    public async Task Trigger_on_a_client_without_a_registry_throws()
    {
        var storage = Storage();
        string name = JobTypeResolver.GetTypeName<RanJob>();
        await storage.UpsertRecurringJobAsync(
            new RecurringJobRecord
            {
                Id = "ran",
                JobTypeName = name,
                CronExpression = "0 0 * * *",
            }
        );
        var client = new JobClient(storage, _options);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.TriggerRecurringAsync("ran"));

        Assert.Equal($"Cannot resolve job type: {name}; register it with AddJob", ex.Message);
        Assert.Empty(await storage.GetJobsByStateAsync(JobState.Enqueued, 0, 10));
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

        public List<string> Errors => [.. _entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message)];

        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => _entries.Enqueue((level, message));

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) { }
    }

    /// <summary>Delegates to a file store; can hold or fail the scan's state queries, claim nothing, and count recurring reads.</summary>
    private sealed class ProbeStorage(IJobStorage inner) : IJobStorage
    {
        private int _recurringReads;

        public Task? Gate { get; set; }

        public Exception? ScanError { get; set; }

        public bool ClaimNothing { get; set; }

        public int RecurringReads => Volatile.Read(ref _recurringReads);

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

        public async Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(
            JobState state,
            int skip = 0,
            int take = 50,
            CancellationToken cancellationToken = default
        )
        {
            if (Gate is not null)
                await Gate;
            if (ScanError is not null)
                throw ScanError;
            return await inner.GetJobsByStateAsync(state, skip, take, cancellationToken);
        }

        public Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default) =>
            ClaimNothing ? Task.FromResult<JobRecord?>(null) : inner.FetchNextJobAsync(serverName, cancellationToken);

        public Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _recurringReads);
            return inner.GetAllRecurringJobsAsync(cancellationToken);
        }

        public Task CreateJobAsync(JobRecord job, CancellationToken cancellationToken = default) =>
            inner.CreateJobAsync(job, cancellationToken);

        public Task<JobRecord?> GetJobAsync(string jobId, CancellationToken cancellationToken = default) =>
            inner.GetJobAsync(jobId, cancellationToken);

        public Task<bool> UpdateJobAsync(JobRecord job, JobState expectedState, CancellationToken cancellationToken = default) =>
            inner.UpdateJobAsync(job, expectedState, cancellationToken);

        public Task DeleteJobAsync(string jobId, CancellationToken cancellationToken = default) =>
            inner.DeleteJobAsync(jobId, cancellationToken);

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
