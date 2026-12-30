using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Cron;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs;

// Acceptance tests of the jobs-reliability spec (A1 to A40), written from the spec's statements.
public sealed class JobsReliabilityAcceptanceTests : IDisposable
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Quarter = TimeSpan.FromMinutes(15);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "darkraise_accept_" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<FileJobStorage> _stores = [];
    private readonly List<JobServer> _servers = [];
    private readonly ManualClock _clock = new();
    private readonly JobsRecordingLogger _logger = new();
    private readonly Gates _gates = new();
    private readonly JobsOptions _options = new()
    {
        WorkerCount = 1,
        PollingInterval = TimeSpan.FromMilliseconds(10),
        SchedulePollingInterval = TimeSpan.FromDays(1),
        MaintenanceInterval = TimeSpan.FromDays(1),
        AbandonedJobSweepInterval = TimeSpan.FromDays(1),
        AbandonedJobTimeout = Hour,
        ShutdownTimeout = TimeSpan.FromSeconds(30),
        ServerName = "server",
    };
    private readonly ServiceContainer _container = new();
    private readonly FileJobStorage _store;
    private readonly string _directory;
    private readonly AcceptanceHookStorage _hook;
    private readonly JobRegistry _registry;
    private readonly JobClient _client;
    private readonly JobClient _rawClient;

    public JobsReliabilityAcceptanceTests()
    {
        Directory.CreateDirectory(_root);
        _directory = NewDirectory();
        _store = Open(_directory, _logger);
        _hook = new AcceptanceHookStorage(_store);
        _container.AddSingleton(_gates);
        _container
            .AddJobs()
            .UseStorage(_hook)
            .AddJob<BlockingJob>()
            .AddJob<ObservingJob>()
            .AddJob<ThrowingJob>()
            .AddJob<QuickJob>();
        _registry = _container.GetRequiredService<JobRegistry>();
        _client = new JobClient(_hook, _options, null, _registry);
        _rawClient = new JobClient(_store, _options, null, _registry);
    }

    public void Dispose()
    {
        _gates.Release.TrySetResult();
        _options.ShutdownTimeout = TimeSpan.Zero;
        foreach (var server in _servers)
        {
            try
            {
                server.Dispose();
            }
            catch { }
        }

        foreach (var store in _stores)
            store.Dispose();

        try
        {
            Directory.Delete(_root, true);
        }
        catch { }
    }

    // --- Jobs the tests run ---

    public sealed class Gates
    {
        private readonly object _lock = new();
        private readonly Dictionary<int, TaskCompletionSource> _started = [];
        private readonly Dictionary<int, TaskCompletionSource> _cancelled = [];
        private int _count;
        private int _quickRuns;

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int StartedCount
        {
            get
            {
                lock (_lock)
                    return _count;
            }
        }

        public int QuickRuns => Volatile.Read(ref _quickRuns);

        public void CountQuickRun() => Interlocked.Increment(ref _quickRuns);

        public int SignalStarted()
        {
            lock (_lock)
            {
                var index = ++_count;
                Signal(_started, index).TrySetResult();
                return index;
            }
        }

        public void SignalCancelled(int index)
        {
            lock (_lock)
                Signal(_cancelled, index).TrySetResult();
        }

        public Task Started(int index)
        {
            lock (_lock)
                return Signal(_started, index).Task;
        }

        public Task Cancelled(int index)
        {
            lock (_lock)
                return Signal(_cancelled, index).Task;
        }

        private static TaskCompletionSource Signal(Dictionary<int, TaskCompletionSource> signals, int index)
        {
            if (!signals.TryGetValue(index, out var signal))
            {
                signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                signals[index] = signal;
            }

            return signal;
        }
    }

    public sealed class BlockingJob(Gates gates) : IJob
    {
        public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            gates.SignalStarted();
            await gates.Release.Task;
        }
    }

    public sealed class ObservingJob(Gates gates) : IJob
    {
        public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            var index = gates.SignalStarted();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                gates.SignalCancelled(index);
                throw;
            }
        }
    }

    [JobRetry(1)]
    public sealed class ThrowingJob(Gates gates) : IJob
    {
        public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            gates.SignalStarted();
            await gates.Release.Task;
            throw new InvalidOperationException("boom");
        }
    }

    public sealed class QuickJob(Gates gates) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            gates.CountQuickRun();
            return Task.CompletedTask;
        }
    }

    // --- D1: durable files ---

    [Fact(DisplayName = "A1: an unreadable jobs.json is restored from a readable backup and the corrupt bytes are kept")]
    public async Task a1_unreadable_jobs_file_is_restored_from_the_backup()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "jobs.json");
        var writer = Open(directory);
        await writer.CreateJobAsync(Job("j1"));
        await writer.CreateJobAsync(Job("j2"));
        var backupBytes = File.ReadAllBytes(path + ".bak");
        var corrupt = Encoding.UTF8.GetBytes("{ this is not json");
        File.WriteAllBytes(path, corrupt);

        var reader = Open(directory);
        var jobs = await reader.GetJobsByStateAsync(JobState.Enqueued);

        Assert.Equal(new[] { "j1" }, jobs.Select(job => job.Id).Order(StringComparer.Ordinal).ToArray());
        var restored = File.ReadAllText(path);
        Assert.Contains("\"j1\"", restored);
        Assert.DoesNotContain("\"j2\"", restored);
        var kept = Assert.Single(KeptCopies(path));
        Assert.Matches(KeptCopyRegex(@"jobs\.json"), Path.GetFileName(kept));
        Assert.Equal(corrupt, File.ReadAllBytes(kept));
        Assert.Equal(backupBytes, File.ReadAllBytes(path + ".bak"));
    }

    [Fact(DisplayName = "A2: an unreadable jobs.json with no backup throws on every job operation and is left unchanged")]
    public async Task a2_unreadable_jobs_file_without_backup_throws_and_stays_unchanged()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "jobs.json");
        await Open(directory).CreateJobAsync(Job("j1"));
        var corrupt = Encoding.UTF8.GetBytes("definitely not json");
        File.WriteAllBytes(path, corrupt);
        var reader = Open(directory);

        var first = await Assert.ThrowsAsync<JobStorageCorruptedException>(() => reader.GetJobAsync("j1"));
        await Assert.ThrowsAsync<JobStorageCorruptedException>(() => reader.CreateJobAsync(Job("j9")));
        await Assert.ThrowsAsync<JobStorageCorruptedException>(() => reader.GetJobsByStateAsync(JobState.Enqueued));

        Assert.Equal(path, first.FilePath);
        Assert.Matches(KeptCopyRegex(@"jobs\.json"), Path.GetFileName(first.PreservedCopyPath));
        Assert.Equal(corrupt, File.ReadAllBytes(first.PreservedCopyPath));
        Assert.Equal(corrupt, File.ReadAllBytes(path));
        Assert.Single(KeptCopies(path));

        Func<Task>[] operations =
        [
            () => reader.UpdateJobAsync(Job("j1"), JobState.Enqueued),
            () => reader.DeleteJobAsync("j1"),
            () => reader.FetchNextJobAsync("s"),
            () => reader.RenewClaimAsync(Job("j1"), Now),
            () => reader.GetDueScheduledJobsAsync(Now),
            () => reader.FetchAndEnqueueDueScheduledJobsAsync(Now),
            () => reader.GetJobsReadyForRetryAsync(Now),
            () => reader.GetContinuationsAsync("j1"),
            () => reader.GetStatisticsAsync(),
            () => reader.PurgeJobsAsync(Now, Now),
            () => reader.RequeueAbandonedJobsAsync(Now),
        ];
        foreach (var operation in operations)
            await Assert.ThrowsAsync<JobStorageCorruptedException>(operation);

        Assert.Equal(corrupt, File.ReadAllBytes(path));
        Assert.Single(KeptCopies(path));
    }

    [Fact(DisplayName = "A3: two different corruptions of jobs.json leave two kept copies, each with its own bytes")]
    public async Task a3_two_corruptions_leave_two_kept_copies()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "jobs.json");
        await Open(directory).CreateJobAsync(Job("j1"));
        var first = Encoding.UTF8.GetBytes("first corruption");
        var second = Encoding.UTF8.GetBytes("a second, different corruption");

        File.WriteAllBytes(path, first);
        await Assert.ThrowsAsync<JobStorageCorruptedException>(() => Open(directory).GetJobAsync("j1"));
        File.WriteAllBytes(path, second);
        await Assert.ThrowsAsync<JobStorageCorruptedException>(() => Open(directory).GetJobAsync("j1"));

        var contents = KeptCopies(path).Select(File.ReadAllBytes).ToList();
        Assert.Equal(2, contents.Count);
        Assert.Single(contents, content => content.SequenceEqual(first));
        Assert.Single(contents, content => content.SequenceEqual(second));
    }

    [Fact(DisplayName = "A4: a missing jobs.json is restored from a readable backup")]
    public async Task a4_missing_jobs_file_is_restored_from_the_backup()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "jobs.json");
        var writer = Open(directory);
        await writer.CreateJobAsync(Job("j1"));
        await writer.CreateJobAsync(Job("j2"));
        File.Delete(path);

        var jobs = await Open(directory).GetJobsByStateAsync(JobState.Enqueued);

        Assert.Equal(new[] { "j1" }, jobs.Select(job => job.Id).Order(StringComparer.Ordinal).ToArray());
        Assert.True(File.Exists(path));
        Assert.Contains("\"j1\"", File.ReadAllText(path));
    }

    [Fact(DisplayName = "A5: recurring.json with a readable backup is restored and the corrupt bytes are kept")]
    public async Task a5_unreadable_recurring_file_is_restored_from_the_backup()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "recurring.json");
        var writer = Open(directory);
        await writer.UpsertRecurringJobAsync(Recurring("r1"));
        await writer.UpsertRecurringJobAsync(Recurring("r2"));
        var backupBytes = File.ReadAllBytes(path + ".bak");
        var corrupt = Encoding.UTF8.GetBytes("[ {broken");
        File.WriteAllBytes(path, corrupt);

        var recurring = await Open(directory).GetAllRecurringJobsAsync();

        Assert.Equal(new[] { "r1" }, recurring.Select(job => job.Id).Order(StringComparer.Ordinal).ToArray());
        var restored = File.ReadAllText(path);
        Assert.Contains("\"r1\"", restored);
        Assert.DoesNotContain("\"r2\"", restored);
        var kept = Assert.Single(KeptCopies(path));
        Assert.Matches(KeptCopyRegex(@"recurring\.json"), Path.GetFileName(kept));
        Assert.Equal(corrupt, File.ReadAllBytes(kept));
        Assert.Equal(backupBytes, File.ReadAllBytes(path + ".bak"));
    }

    [Fact(DisplayName = "A5: recurring.json with no readable backup throws on every operation and is left unchanged")]
    public async Task a5_unreadable_recurring_file_without_backup_throws_and_stays_unchanged()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "recurring.json");
        await Open(directory).UpsertRecurringJobAsync(Recurring("r1"));
        var corrupt = Encoding.UTF8.GetBytes("recurring garbage");
        File.WriteAllBytes(path, corrupt);
        var reader = Open(directory);

        var first = await Assert.ThrowsAsync<JobStorageCorruptedException>(() => reader.GetAllRecurringJobsAsync());
        await Assert.ThrowsAsync<JobStorageCorruptedException>(() => reader.GetRecurringJobAsync("r1"));
        await Assert.ThrowsAsync<JobStorageCorruptedException>(() => reader.UpsertRecurringJobAsync(Recurring("r9")));

        Assert.Equal(path, first.FilePath);
        Assert.Matches(KeptCopyRegex(@"recurring\.json"), Path.GetFileName(first.PreservedCopyPath));
        Assert.Equal(corrupt, File.ReadAllBytes(first.PreservedCopyPath));
        Assert.Equal(corrupt, File.ReadAllBytes(path));
        Assert.Single(KeptCopies(path));

        await Assert.ThrowsAsync<JobStorageCorruptedException>(() => reader.DeleteRecurringJobAsync("r1"));
        await Assert.ThrowsAsync<JobStorageCorruptedException>(() => reader.TryAdvanceRecurringJobAsync(Recurring("r1"), null));
        Assert.Equal(corrupt, File.ReadAllBytes(path));
        Assert.Single(KeptCopies(path));
    }

    [Fact(DisplayName = "A6: an unreadable history file with no backup is kept, restarts empty and does not throw")]
    public async Task a6_unreadable_history_file_without_backup_restarts_empty()
    {
        var directory = NewDirectory();
        var historyPath = Path.Combine(directory, "history", "j1.json");
        await Open(directory).AddHistoryEntryAsync("j1", Entry("first"));
        var corrupt = Encoding.UTF8.GetBytes("history garbage");
        File.WriteAllBytes(historyPath, corrupt);
        var reader = Open(directory);

        var history = await reader.GetJobHistoryAsync("j1");

        Assert.Empty(history);
        var kept = Assert.Single(KeptCopies(historyPath));
        Assert.Equal(corrupt, File.ReadAllBytes(kept));

        await reader.AddHistoryEntryAsync("j1", Entry("again"));
        Assert.Equal(new[] { "again" }, (await reader.GetJobHistoryAsync("j1")).Select(entry => entry.Reason!).ToArray());
    }

    [Fact(DisplayName = "A7: an unreadable history file with a readable backup is restored and its corrupt bytes are kept")]
    public async Task a7_unreadable_history_file_is_restored_from_the_backup()
    {
        var directory = NewDirectory();
        var historyPath = Path.Combine(directory, "history", "j1.json");
        var writer = Open(directory);
        await writer.AddHistoryEntryAsync("j1", Entry("first"));
        await writer.AddHistoryEntryAsync("j1", Entry("second"));
        var backupBytes = File.ReadAllBytes(historyPath + ".bak");
        var corrupt = Encoding.UTF8.GetBytes("[ {history broken");
        File.WriteAllBytes(historyPath, corrupt);

        var history = await Open(directory).GetJobHistoryAsync("j1");

        Assert.Equal(new[] { "first" }, history.Select(entry => entry.Reason!).ToArray());
        var kept = Assert.Single(KeptCopies(historyPath));
        Assert.Equal(corrupt, File.ReadAllBytes(kept));
        Assert.Equal(backupBytes, File.ReadAllBytes(historyPath + ".bak"));
        Assert.Contains("first", File.ReadAllText(historyPath));
        Assert.DoesNotContain("second", File.ReadAllText(historyPath));
    }

    [Fact(
        DisplayName = "A8: empty, null, null-element, null-id and duplicate-id jobs.json files are unreadable, never an empty queue"
    )]
    public async Task a8_structurally_invalid_jobs_files_are_unreadable()
    {
        (string Name, string Content)[] variants =
        [
            ("zero length", ""),
            ("null literal", "null"),
            ("null element", "[null]"),
            ("null id", """[{"id": null, "jobTypeName": "T, A", "state": 0}]"""),
            (
                "duplicate ids",
                """[{"id": "dup", "jobTypeName": "T, A", "state": 0}, {"id": "dup", "jobTypeName": "T, A", "state": 0}]"""
            ),
        ];
        var problems = new List<string>();

        foreach (var (name, content) in variants)
        {
            var bytes = Encoding.UTF8.GetBytes(content);

            var bare = NewDirectory();
            var barePath = Path.Combine(bare, "jobs.json");
            File.WriteAllBytes(barePath, bytes);
            try
            {
                var jobs = await Open(bare).GetJobsByStateAsync(JobState.Enqueued);
                problems.Add($"{name}: read as {jobs.Count} jobs without a backup");
            }
            catch (JobStorageCorruptedException)
            {
                if (!File.ReadAllBytes(barePath).SequenceEqual(bytes))
                    problems.Add($"{name}: the file changed");
                if (KeptCopies(barePath).Length != 1)
                    problems.Add($"{name}: {KeptCopies(barePath).Length} kept copies");
            }

            var backed = NewDirectory();
            var backedPath = Path.Combine(backed, "jobs.json");
            var writer = Open(backed);
            await writer.CreateJobAsync(Job("j1"));
            await writer.CreateJobAsync(Job("j2"));
            File.WriteAllBytes(backedPath, bytes);
            try
            {
                var ids = (await Open(backed).GetJobsByStateAsync(JobState.Enqueued)).Select(job => job.Id).ToArray();
                if (!ids.SequenceEqual(["j1"]))
                    problems.Add($"{name}: with a backup the queue was [{string.Join(",", ids)}]");
            }
            catch (JobStorageCorruptedException)
            {
                problems.Add($"{name}: threw although a readable backup exists");
            }
        }

        Assert.Empty(problems);
    }

    [Fact(DisplayName = "A9: after a write that replaced a store file, its .bak holds the previous content")]
    public async Task a9_a_write_keeps_the_previous_content_as_backup()
    {
        var directory = NewDirectory();
        var store = Open(directory);

        await store.CreateJobAsync(Job("j1"));
        var jobsBefore = File.ReadAllBytes(Path.Combine(directory, "jobs.json"));
        await store.CreateJobAsync(Job("j2"));
        Assert.Equal(jobsBefore, File.ReadAllBytes(Path.Combine(directory, "jobs.json.bak")));

        await store.UpsertRecurringJobAsync(Recurring("r1"));
        var recurringBefore = File.ReadAllBytes(Path.Combine(directory, "recurring.json"));
        await store.UpsertRecurringJobAsync(Recurring("r2"));
        Assert.Equal(recurringBefore, File.ReadAllBytes(Path.Combine(directory, "recurring.json.bak")));

        var historyPath = Path.Combine(directory, "history", "j1.json");
        await store.AddHistoryEntryAsync("j1", Entry("first"));
        var historyBefore = File.ReadAllBytes(historyPath);
        await store.AddHistoryEntryAsync("j1", Entry("second"));
        Assert.Equal(historyBefore, File.ReadAllBytes(historyPath + ".bak"));
    }

    [Fact(DisplayName = "A10: restoring warns once, saying the last change is lost only for an unreadable file")]
    public async Task a10_a_restore_writes_one_warning()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "jobs.json");
        var writer = Open(directory);
        await writer.CreateJobAsync(Job("j1"));
        await writer.CreateJobAsync(Job("j2"));
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes("unreadable"));

        var unreadableLogger = new JobsRecordingLogger();
        var reader = Open(directory, unreadableLogger);
        await reader.GetJobsByStateAsync(JobState.Enqueued);
        await reader.GetJobsByStateAsync(JobState.Enqueued);

        var warning = Assert.Single(unreadableLogger.Warnings);
        var kept = Assert.Single(KeptCopies(path));
        Assert.Contains(path, warning);
        Assert.Contains(kept, warning);
        Assert.Contains("last change", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("lost", warning, StringComparison.OrdinalIgnoreCase);

        File.Delete(path);
        var missingLogger = new JobsRecordingLogger();
        await Open(directory, missingLogger).GetJobsByStateAsync(JobState.Enqueued);

        var missingWarning = Assert.Single(missingLogger.Warnings);
        Assert.Contains(path, missingWarning);
        Assert.Contains("The last change to the file may be lost.", missingWarning);
        Assert.DoesNotContain("is lost", missingWarning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "A11: purging a job deletes its history file and that file's backup")]
    public async Task a11_purge_deletes_the_history_file_and_its_backup()
    {
        var directory = NewDirectory();
        var historyPath = Path.Combine(directory, "history", "j1.json");
        var store = Open(directory);
        var job = Job("j1", JobState.Succeeded);
        job.CompletedAt = Now.AddDays(-1);
        await store.CreateJobAsync(job);
        await store.AddHistoryEntryAsync("j1", Entry("first"));
        await store.AddHistoryEntryAsync("j1", Entry("second"));
        Assert.True(File.Exists(historyPath));
        Assert.True(File.Exists(historyPath + ".bak"));

        var purged = await store.PurgeJobsAsync(Now, Now);

        Assert.Equal(1, purged);
        Assert.False(File.Exists(historyPath));
        Assert.False(File.Exists(historyPath + ".bak"));
    }

    // --- D2, D3: claims and heartbeat ---

    [Fact(DisplayName = "A12: a Processing job whose claim was renewed within AbandonedJobTimeout is not swept")]
    public async Task a12_a_renewed_job_is_not_swept()
    {
        await _store.CreateJobAsync(Job("j1"));
        var claimed = await _store.FetchNextJobAsync("s");
        var startedAt = claimed!.StartedAt;
        for (var i = 0; i < 6; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(30));
            Assert.True(await _store.RenewClaimAsync(claimed, Now));
        }

        _clock.Advance(TimeSpan.FromMinutes(30));
        await Maintenance(_store).SweepAbandonedJobsAsync(Now, default);

        var stored = await _store.GetJobAsync("j1");
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Equal(startedAt, stored.StartedAt);
        Assert.True(Now - stored.StartedAt!.Value >= TimeSpan.FromHours(3));
        Assert.DoesNotContain(await _store.GetJobHistoryAsync("j1"), entry => entry.State == JobState.Enqueued);
    }

    [Fact(
        DisplayName = "A13: a Processing job whose last heartbeat is older than AbandonedJobTimeout is re-enqueued and cleared"
    )]
    public async Task a13_a_job_with_a_stale_heartbeat_is_swept_and_its_claim_cleared()
    {
        await _store.CreateJobAsync(Job("j1"));
        var claimed = await _store.FetchNextJobAsync("s");
        _clock.Advance(TimeSpan.FromMinutes(50));
        Assert.True(await _store.RenewClaimAsync(claimed!, Now));
        var maintenance = Maintenance(_store);

        _clock.Advance(TimeSpan.FromMinutes(40));
        await maintenance.SweepAbandonedJobsAsync(Now, default);
        Assert.Equal(JobState.Processing, (await _store.GetJobAsync("j1"))!.State);

        _clock.Advance(TimeSpan.FromMinutes(20) + TimeSpan.FromSeconds(1));
        await maintenance.SweepAbandonedJobsAsync(Now, default);

        var stored = await _store.GetJobAsync("j1");
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.ClaimId);
        Assert.Null(stored.HeartbeatAt);
        Assert.Null(stored.StartedAt);
        Assert.Null(stored.ServerName);
    }

    [Fact(DisplayName = "A14: a job running three times AbandonedJobTimeout with a live executor runs once and succeeds")]
    public async Task a14_a_long_running_job_is_never_swept_while_its_executor_lives()
    {
        var server = NewServer();
        await server.StartAsync();
        var id = await _client.EnqueueAsync<BlockingJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await ArmedAsync(1);
        var maintenance = Maintenance(_hook);

        for (var step = 1; step <= 12; step++)
        {
            await AdvanceAsync(Quarter);
            await _hook.RenewalCompleted(step).WaitAsync(Bound);
            await maintenance.SweepAbandonedJobsAsync(Now, default);
            Assert.Equal(JobState.Processing, await StateAsync(id));
            await ArmedAsync(1);
        }

        Assert.Equal(1, _gates.StartedCount);
        _gates.Release.TrySetResult();
        Assert.True(await _hook.UpdateReturned(id, JobState.Succeeded).WaitAsync(Bound));

        Assert.Equal(JobState.Succeeded, await StateAsync(id));
        Assert.Equal(1, _gates.StartedCount);
        Assert.Single(await _store.GetJobHistoryAsync(id), entry => entry.State == JobState.Processing);
    }

    [Fact(
        DisplayName = "A15: when a renewal reports the claim lost, the job's token is cancelled and the execution writes nothing"
    )]
    public async Task a15_a_lost_claim_cancels_the_execution_and_writes_nothing()
    {
        var server = NewServer();
        await server.StartAsync();
        var id = await _client.EnqueueAsync<ObservingJob>();
        var continuation = await _client.ContinueWithAsync<QuickJob>(id);
        await _gates.Started(1).WaitAsync(Bound);
        await ArmedAsync(1);
        _hook.FetchReturnsNothing = true;
        await Maintenance(_hook).SweepAbandonedJobsAsync(Now + 2 * Hour, default);
        Assert.Equal(JobState.Enqueued, await StateAsync(id));
        var historyBefore = (await _store.GetJobHistoryAsync(id)).Count;
        var continuationHistoryBefore = (await _store.GetJobHistoryAsync(continuation)).Count;

        await AdvanceAsync(Quarter);
        await _gates.Cancelled(1).WaitAsync(Bound);
        await _hook.FetchStartedAfterReturns(id, 1).WaitAsync(Bound);

        var stored = await _store.GetJobAsync(id);
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.CompletedAt);
        Assert.Equal(historyBefore, (await _store.GetJobHistoryAsync(id)).Count);
        Assert.Equal(JobState.AwaitingParent, await StateAsync(continuation));
        Assert.Equal(continuationHistoryBefore, (await _store.GetJobHistoryAsync(continuation)).Count);
    }

    [Fact(
        DisplayName = "A16: a stale worker's success leaves the job Processing under the second claim, with no history or continuation"
    )]
    public async Task a16_a_stale_success_changes_nothing()
    {
        var (id, continuation, second, _) = await StartStaleAsync<BlockingJob>();
        var historyBefore = (await _store.GetJobHistoryAsync(id)).Count;

        _gates.Release.TrySetResult();
        await _hook.FetchStartedAfterReturns(id, 1).WaitAsync(Bound);

        var stored = await _store.GetJobAsync(id);
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Equal(second.ClaimId, stored.ClaimId);
        Assert.Equal("second", stored.ServerName);
        Assert.Equal(historyBefore, (await _store.GetJobHistoryAsync(id)).Count);
        Assert.DoesNotContain(await _store.GetJobHistoryAsync(id), entry => entry.State == JobState.Succeeded);
        Assert.Equal(JobState.AwaitingParent, await StateAsync(continuation));
        Assert.Equal(1, (await _store.GetJobHistoryAsync(continuation)).Count);
    }

    [Fact(DisplayName = "A17: a stale worker's failure leaves the retry count, history and continuation unchanged")]
    public async Task a17_a_stale_failure_changes_nothing()
    {
        var (id, continuation, second, _) = await StartStaleAsync<ThrowingJob>();
        var historyBefore = (await _store.GetJobHistoryAsync(id)).Count;

        _gates.Release.TrySetResult();
        await _hook.FetchStartedAfterReturns(id, 1).WaitAsync(Bound);

        var stored = await _store.GetJobAsync(id);
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Equal(second.ClaimId, stored.ClaimId);
        Assert.Equal(0, stored.RetryCount);
        Assert.Null(stored.LastError);
        Assert.Equal(historyBefore, (await _store.GetJobHistoryAsync(id)).Count);
        Assert.DoesNotContain(await _store.GetJobHistoryAsync(id), entry => entry.State == JobState.Failed);
        Assert.Equal(JobState.AwaitingParent, await StateAsync(continuation));
        Assert.Equal(1, (await _store.GetJobHistoryAsync(continuation)).Count);
    }

    [Fact(DisplayName = "A17: a stale worker's cancellation leaves the retry count, history and continuation unchanged")]
    public async Task a17_a_stale_cancellation_changes_nothing()
    {
        var signal = new JobCancellationSignal();
        var (id, continuation, second, _) = await StartStaleAsync<ObservingJob>(signal);
        var historyBefore = (await _store.GetJobHistoryAsync(id)).Count;

        Assert.True(signal.TryCancel(id));
        await _gates.Cancelled(1).WaitAsync(Bound);
        await _hook.FetchStartedAfterReturns(id, 1).WaitAsync(Bound);

        var stored = await _store.GetJobAsync(id);
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Equal(second.ClaimId, stored.ClaimId);
        Assert.Equal(0, stored.RetryCount);
        Assert.Equal(historyBefore, (await _store.GetJobHistoryAsync(id)).Count);
        Assert.DoesNotContain(await _store.GetJobHistoryAsync(id), entry => entry.State == JobState.Cancelled);
        Assert.Equal(JobState.AwaitingParent, await StateAsync(continuation));
        Assert.Equal(1, (await _store.GetJobHistoryAsync(continuation)).Count);
    }

    [Fact(DisplayName = "A18: a job deleted while it ran stays Deleted, writes no completion and fails its continuations")]
    public async Task a18_a_deleted_running_job_stays_deleted()
    {
        var server = NewServer();
        await server.StartAsync();
        var id = await _client.EnqueueAsync<BlockingJob>();
        var continuation = await _client.ContinueWithAsync<QuickJob>(id);
        await _gates.Started(1).WaitAsync(Bound);

        Assert.True(await _client.DeleteAsync(id));
        var historyBefore = (await _store.GetJobHistoryAsync(id)).Count;
        _gates.Release.TrySetResult();
        await _hook.FetchStartedAfterReturns(id, 1).WaitAsync(Bound);

        Assert.Equal(JobState.Deleted, await StateAsync(id));
        var history = await _store.GetJobHistoryAsync(id);
        Assert.Equal(historyBefore, history.Count);
        Assert.DoesNotContain(history, entry => entry.State is JobState.Succeeded or JobState.Failed or JobState.Cancelled);
        Assert.Equal(JobState.Failed, await StateAsync(continuation));
        Assert.DoesNotContain(await _store.GetJobHistoryAsync(continuation), entry => entry.State == JobState.Enqueued);
        Assert.Equal(0, _gates.QuickRuns);
    }

    [Fact(
        DisplayName = "A19: CancelAsync on a Processing job records the request and the job ends Cancelled with its history entry"
    )]
    public async Task a19_cancel_on_a_running_job_cancels_it()
    {
        var signal = new JobCancellationSignal();
        var client = new JobClient(_hook, _options, signal, _registry);
        var server = NewServer(signal: signal);
        await server.StartAsync();
        var id = await client.EnqueueAsync<ObservingJob>();
        await _gates.Started(1).WaitAsync(Bound);

        Assert.True(await client.CancelAsync(id));
        await _gates.Cancelled(1).WaitAsync(Bound);
        Assert.True(await _hook.UpdateReturned(id, JobState.Cancelled).WaitAsync(Bound));
        // The executor writes the Cancelled history entry after the update, and the only worker fetches again after both.
        await _hook.FetchStartedAfterReturns(id, 1).WaitAsync(Bound);

        var stored = await _store.GetJobAsync(id);
        Assert.Equal(JobState.Cancelled, stored!.State);
        Assert.NotNull(stored.CancellationRequestedAt);
        Assert.Contains(await _store.GetJobHistoryAsync(id), entry => entry.State == JobState.Cancelled);
    }

    [Fact(DisplayName = "A20: a new FileJobStorage over the same directory refuses an update that carries a stale claim")]
    public async Task a20_a_stale_claim_is_refused_by_a_new_store()
    {
        var directory = NewDirectory();
        var first = Open(directory);
        await first.CreateJobAsync(Job("j1"));
        var stale = await first.FetchNextJobAsync("one");
        await Open(directory).RequeueAbandonedJobsAsync(Now + 2 * Hour);
        var current = await Open(directory).FetchNextJobAsync("two");
        Assert.Equal("j1", current!.Id);

        var other = Open(directory);
        stale!.State = JobState.Succeeded;
        Assert.False(await other.UpdateJobAsync(stale, JobState.Processing));

        var stored = await other.GetJobAsync("j1");
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Equal("two", stored.ServerName);
        current.State = JobState.Succeeded;
        Assert.True(await other.UpdateJobAsync(current, JobState.Processing));
    }

    [Fact(DisplayName = "A21: a jobs.json from before the change loads and its Processing job is swept by StartedAt")]
    public async Task a21_an_old_format_file_loads_and_is_swept_by_start_time()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "jobs.json");
        const string json = """
            [
              { "id": "old", "jobTypeName": "T, A", "state": 2, "createdAt": "2026-10-14T00:00:00Z", "startedAt": "2026-10-15T00:00:00Z", "serverName": "legacy", "retryCount": 0, "maxRetries": 3 },
              { "id": "fresh", "jobTypeName": "T, A", "state": 2, "createdAt": "2026-10-14T00:00:00Z", "startedAt": "2026-10-15T23:30:00Z", "serverName": "legacy", "retryCount": 0, "maxRetries": 3 }
            ]
            """;
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(json)]);
        var store = Open(directory);

        var loaded = await store.GetJobAsync("old");
        Assert.Equal(JobState.Processing, loaded!.State);
        Assert.Null(loaded.ClaimId);
        Assert.Null(loaded.HeartbeatAt);

        var now = new DateTime(2026, 10, 16, 0, 0, 0, DateTimeKind.Utc);
        await Maintenance(store).SweepAbandonedJobsAsync(now, default);

        var old = await store.GetJobAsync("old");
        Assert.Equal(JobState.Enqueued, old!.State);
        Assert.Null(old.StartedAt);
        Assert.Null(old.ServerName);
        Assert.Null(old.ClaimId);
        Assert.Null(old.HeartbeatAt);
        Assert.Equal(JobState.Processing, (await store.GetJobAsync("fresh"))!.State);
    }

    [Fact(
        DisplayName = "A22: when the store refuses the shutdown re-enqueue, no 're-enqueued due to server shutdown' entry is written"
    )]
    public async Task a22_a_refused_shutdown_reenqueue_writes_no_history()
    {
        var (id, _, second, server) = await StartStaleAsync<ObservingJob>();

        await server.StopAsync().WaitAsync(Bound);
        await _gates.Cancelled(1).WaitAsync(Bound);

        Assert.DoesNotContain(await _store.GetJobHistoryAsync(id), entry => entry.Reason == "Re-enqueued due to server shutdown");
        var stored = await _store.GetJobAsync(id);
        Assert.Equal(JobState.Processing, stored!.State);
        Assert.Equal(second.ClaimId, stored.ClaimId);
    }

    // --- D4: recurring jobs ---

    [Fact(DisplayName = "A23: two schedulers over one file store and one due occurrence create exactly one job")]
    public async Task a23_two_schedulers_fire_an_occurrence_once()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 30, DateTimeKind.Utc);
        var shared = Open(NewDirectory());
        var splitDirectory = NewDirectory();
        var first = Open(splitDirectory);
        var firstTwin = Open(splitDirectory);

        for (var i = 0; i < 25; i++)
        {
            await shared.UpsertRecurringJobAsync(DueRecurring($"shared-{i}"));
            await first.UpsertRecurringJobAsync(DueRecurring($"split-{i}"));
            var sharedA = new RecurringJobScheduler(shared, _options, _logger, _registry);
            var sharedB = new RecurringJobScheduler(shared, _options, _logger, _registry);
            var splitA = new RecurringJobScheduler(first, _options, _logger, _registry);
            var splitB = new RecurringJobScheduler(firstTwin, _options, _logger, _registry);

            await Task.WhenAll(
                Task.Run(() => sharedA.RunOnceAsync(now, default)),
                Task.Run(() => sharedB.RunOnceAsync(now, default)),
                Task.Run(() => splitA.RunOnceAsync(now, default)),
                Task.Run(() => splitB.RunOnceAsync(now, default))
            );
        }

        var sharedJobs = await shared.GetJobsByStateAsync(JobState.Enqueued, 0, 1000);
        var splitJobs = await first.GetJobsByStateAsync(JobState.Enqueued, 0, 1000);
        for (var i = 0; i < 25; i++)
        {
            Assert.Single(sharedJobs, job => job.RecurringJobId == $"shared-{i}");
            Assert.Single(splitJobs, job => job.RecurringJobId == $"split-{i}");
        }

        Assert.Equal(25, sharedJobs.Count);
        Assert.Equal(25, splitJobs.Count);
    }

    [Fact(
        DisplayName = "A24: a recurring job removed between a scheduler's read and its advance is not recreated and creates no job"
    )]
    public async Task a24_a_removed_recurring_job_is_not_recreated()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 30, DateTimeKind.Utc);
        await _store.UpsertRecurringJobAsync(DueRecurring("r1"));
        _hook.AfterGetAllRecurring = () => _store.DeleteRecurringJobAsync("r1");
        var scheduler = new RecurringJobScheduler(_hook, _options, _logger, _registry);

        await scheduler.RunOnceAsync(now, default);

        Assert.Null(await _store.GetRecurringJobAsync("r1"));
        Assert.Empty(await _store.GetAllRecurringJobsAsync());
        Assert.Empty(await _store.GetJobsByStateAsync(JobState.Enqueued, 0, 100));
        Assert.Equal(0, (await _store.GetStatisticsAsync()).Enqueued);
    }

    [Fact(DisplayName = "A25: a trigger that read the record before a scheduler advanced it leaves NextExecutionAt advanced")]
    public async Task a25_a_trigger_does_not_move_the_next_execution_back()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 30, DateTimeKind.Utc);
        var due = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var advanced = new DateTime(2026, 12, 1, 10, 1, 0, DateTimeKind.Utc);
        await _store.UpsertRecurringJobAsync(DueRecurring("r1"));
        var scheduler = new RecurringJobScheduler(_store, _options, _logger, _registry);
        _hook.AfterGetRecurring = () => scheduler.RunOnceAsync(now, default);

        var triggered = await _client.TriggerRecurringAsync("r1");

        var record = await _store.GetRecurringJobAsync("r1");
        Assert.Equal(advanced, record!.NextExecutionAt);
        Assert.NotEqual(due, record.NextExecutionAt);
        await scheduler.RunOnceAsync(now, default);
        var jobs = await _store.GetJobsByStateAsync(JobState.Enqueued, 0, 100);
        Assert.Equal(2, jobs.Count(job => job.RecurringJobId == "r1"));
        Assert.Single(jobs, job => job.Id == triggered);
        Assert.Equal(advanced, (await _store.GetRecurringJobAsync("r1"))!.NextExecutionAt);
    }

    [Fact(
        DisplayName = "A26: a store that overrides none of the three new methods still fires recurring jobs, completes jobs and sweeps by StartedAt"
    )]
    public async Task a26_a_store_with_only_the_default_methods_still_works()
    {
        var now = new DateTime(2026, 12, 1, 10, 0, 30, DateTimeKind.Utc);
        var defaults = new DefaultsOnlyStorage(_hook);

        await defaults.UpsertRecurringJobAsync(DueRecurring("r1"));
        await new RecurringJobScheduler(defaults, _options, _logger, _registry).RunOnceAsync(now, default);
        Assert.Single(await _store.GetJobsByStateAsync(JobState.Enqueued, 0, 100), job => job.RecurringJobId == "r1");
        var recurring = await _store.GetRecurringJobAsync("r1");
        Assert.Equal(new DateTime(2026, 12, 1, 10, 1, 0, DateTimeKind.Utc), recurring!.NextExecutionAt);

        var server = NewServer(storage: defaults);
        await server.StartAsync();
        var queued = await new JobClient(defaults, _options, null, _registry).EnqueueAsync<QuickJob>();
        Assert.True(await _hook.UpdateReturned(queued, JobState.Succeeded).WaitAsync(Bound));
        Assert.Equal(JobState.Succeeded, await StateAsync(queued));
        await server.StopAsync().WaitAsync(Bound);

        var directory = NewDirectory();
        const string json =
            """[{ "id": "old", "jobTypeName": "T, A", "state": 2, "createdAt": "2026-10-14T00:00:00Z", "startedAt": "2026-10-15T00:00:00Z", "serverName": "legacy", "retryCount": 0, "maxRetries": 3 }]""";
        File.WriteAllBytes(Path.Combine(directory, "jobs.json"), [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(json)]);
        var legacy = new DefaultsOnlyStorage(Open(directory));
        await Maintenance(legacy).SweepAbandonedJobsAsync(new DateTime(2026, 10, 16, 0, 0, 0, DateTimeKind.Utc), default);
        Assert.Equal(JobState.Enqueued, (await legacy.GetJobAsync("old"))!.State);
    }

    // --- D5: continuations ---

    [Fact(
        DisplayName = "A27: when the parent fails permanently, both continuations of the chain end Failed with a history entry each"
    )]
    public async Task a27_a_permanently_failed_parent_fails_the_chain()
    {
        var server = NewServer();
        await server.StartAsync();
        var parent = await _client.EnqueueAsync<ThrowingJob>();
        var (first, second) = await ChainAsync(parent);
        await _gates.Started(1).WaitAsync(Bound);

        _gates.Release.TrySetResult();
        await _hook.FetchStartedAfterReturns(parent, 1).WaitAsync(Bound);

        Assert.Equal(JobState.Failed, await StateAsync(parent));
        await AssertChainFailedAsync(first, second);
    }

    [Fact(
        DisplayName = "A27: when the parent is cancelled, both continuations of the chain end Failed with a history entry each"
    )]
    public async Task a27_a_cancelled_parent_fails_the_chain()
    {
        var signal = new JobCancellationSignal();
        var client = new JobClient(_hook, _options, signal, _registry);
        var server = NewServer(signal: signal);
        await server.StartAsync();
        var parent = await client.EnqueueAsync<ObservingJob>();
        var (first, second) = await ChainAsync(parent);
        await _gates.Started(1).WaitAsync(Bound);

        Assert.True(await client.CancelAsync(parent));
        await _hook.FetchStartedAfterReturns(parent, 1).WaitAsync(Bound);

        Assert.Equal(JobState.Cancelled, await StateAsync(parent));
        await AssertChainFailedAsync(first, second);
    }

    [Fact(
        DisplayName = "A27: when the parent is unregistered, both continuations of the chain end Failed with a history entry each"
    )]
    public async Task a27_an_unregistered_parent_fails_the_chain()
    {
        var parent = Job("parent");
        parent.JobTypeName = "Missing.Job, NotRegisteredAnywhere";
        await _store.CreateJobAsync(parent);
        var (first, second) = await ChainAsync("parent");
        var server = NewServer();
        await server.StartAsync();

        await _hook.FetchStartedAfterReturns("parent", 1).WaitAsync(Bound);

        Assert.Equal(JobState.Failed, await StateAsync("parent"));
        await AssertChainFailedAsync(first, second);
    }

    [Fact(
        DisplayName = "A28: when a parent succeeds, a continuation the client cancelled meanwhile stays Cancelled with no enqueued entry"
    )]
    public async Task a28_a_cancelled_continuation_is_not_enqueued_by_its_parent()
    {
        var server = NewServer();
        await server.StartAsync();
        var parent = await _client.EnqueueAsync<BlockingJob>();
        var plain = await _client.ContinueWithAsync<QuickJob>(parent);
        var raced = await _client.ContinueWithAsync<QuickJob>(parent);
        await _gates.Started(1).WaitAsync(Bound);
        Assert.True(await _rawClient.CancelAsync(plain));
        _hook.AfterGetContinuations = async parentId =>
        {
            if (parentId == parent)
            {
                _hook.AfterGetContinuations = null;
                Assert.True(await _rawClient.CancelAsync(raced));
            }
        };

        _gates.Release.TrySetResult();
        await _hook.FetchStartedAfterReturns(parent, 1).WaitAsync(Bound);

        Assert.Equal(JobState.Succeeded, await StateAsync(parent));
        foreach (var id in new[] { plain, raced })
        {
            Assert.Equal(JobState.Cancelled, await StateAsync(id));
            Assert.DoesNotContain(await _store.GetJobHistoryAsync(id), entry => entry.State == JobState.Enqueued);
        }

        Assert.Equal(0, _gates.QuickRuns);
    }

    [Fact(DisplayName = "A29: CancelAsync on a job that is not running fails every continuation below it")]
    public async Task a29_cancel_on_a_job_that_is_not_running_fails_its_chain()
    {
        foreach (var state in new[] { JobState.Enqueued, JobState.Scheduled, JobState.Failed, JobState.AwaitingParent })
        {
            var parent = $"cancel-{state}";
            var record = Job(parent, state);
            record.ScheduledAt = Now.AddDays(1);
            await _store.CreateJobAsync(record);
            var (first, second) = await ChainAsync(parent);

            Assert.True(await _rawClient.CancelAsync(parent));

            await AssertChainFailedAsync(first, second);
        }
    }

    [Fact(DisplayName = "A29: DeleteAsync on a job in any state, a running one included, fails every continuation below it")]
    public async Task a29_delete_on_a_job_in_any_state_fails_its_chain()
    {
        var states = new[]
        {
            JobState.Enqueued,
            JobState.Scheduled,
            JobState.Processing,
            JobState.Succeeded,
            JobState.Failed,
            JobState.AwaitingParent,
            JobState.Cancelled,
        };
        foreach (var state in states)
        {
            var parent = $"delete-{state}";
            var record = Job(parent, state == JobState.Processing ? JobState.Enqueued : state);
            record.ScheduledAt = Now.AddDays(1);
            await _store.CreateJobAsync(record);
            if (state == JobState.Processing)
            {
                var claimed = await _store.FetchNextJobAsync("s");
                Assert.Equal(parent, claimed!.Id);
            }

            var (first, second) = await ChainAsync(parent);

            Assert.True(await _rawClient.DeleteAsync(parent));

            Assert.Equal(JobState.Deleted, await StateAsync(parent));
            await AssertChainFailedAsync(first, second);
        }
    }

    // --- D6: shutdown ---

    [Fact(
        DisplayName = "A30: StopAsync returns once ShutdownTimeout has passed on the clock, the job stays Processing and a warning names it"
    )]
    public async Task a30_stop_returns_at_the_shutdown_timeout()
    {
        var server = NewServer();
        var id = await TimedOutStopAsync(server);

        Assert.Equal(JobState.Processing, await StateAsync(id));
        Assert.Single(_logger.Warnings, warning => warning.Contains(id, StringComparison.Ordinal));
        Assert.False(server.IsRunning);

        _gates.Release.TrySetResult();
        await _hook.UpdateReturned(id, JobState.Succeeded).WaitAsync(Bound);
    }

    [Fact(
        DisplayName = "A31: StopAsync re-enqueues jobs that observe cancellation and returns without the clock reaching the timeout"
    )]
    public async Task a31_stop_returns_early_for_jobs_that_observe_cancellation()
    {
        _options.WorkerCount = 2;
        var server = NewServer();
        await server.StartAsync();
        var first = await _client.EnqueueAsync<ObservingJob>();
        var second = await _client.EnqueueAsync<ObservingJob>();
        await _gates.Started(2).WaitAsync(Bound);
        var elapsed = _clock.Elapsed;

        await server.StopAsync().WaitAsync(Bound);

        Assert.Equal(elapsed, _clock.Elapsed);
        Assert.False(server.IsRunning);
        foreach (var id in new[] { first, second })
        {
            Assert.Equal(JobState.Enqueued, await StateAsync(id));
            Assert.Contains(await _store.GetJobHistoryAsync(id), entry => entry.Reason == "Re-enqueued due to server shutdown");
        }
    }

    [Fact(
        DisplayName = "A32: a job left Processing by a timed-out stop is swept after AbandonedJobTimeout and the abandoned body's return changes nothing"
    )]
    public async Task a32_an_abandoned_job_is_swept_and_its_late_return_is_ignored()
    {
        var id = await TimedOutStopAsync(NewServer());
        var maintenance = Maintenance(_hook);

        _clock.Advance(TimeSpan.FromMinutes(29));
        await maintenance.SweepAbandonedJobsAsync(Now, default);
        Assert.Equal(JobState.Processing, await StateAsync(id));

        _clock.Advance(TimeSpan.FromMinutes(32));
        await maintenance.SweepAbandonedJobsAsync(Now, default);
        Assert.Equal(JobState.Enqueued, await StateAsync(id));

        _gates.Release.TrySetResult();
        Assert.False(await _hook.UpdateReturned(id, JobState.Succeeded).WaitAsync(Bound));

        var stored = await _store.GetJobAsync(id);
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.ClaimId);
        Assert.Null(stored.CompletedAt);
        Assert.DoesNotContain(await _store.GetJobHistoryAsync(id), entry => entry.State == JobState.Succeeded);
    }

    [Fact(DisplayName = "A33: StartAsync after a timed-out stop runs newly enqueued jobs")]
    public async Task a33_start_after_a_timed_out_stop_runs_new_jobs()
    {
        var server = NewServer();
        var first = await TimedOutStopAsync(server);

        await server.StartAsync();
        var added = await _client.EnqueueAsync<QuickJob>();
        Assert.True(await _hook.UpdateReturned(added, JobState.Succeeded).WaitAsync(Bound));

        Assert.Equal(JobState.Succeeded, await StateAsync(added));
        Assert.Equal(1, _gates.QuickRuns);
        await server.StopAsync().WaitAsync(Bound);
        _gates.Release.TrySetResult();
        await _hook.UpdateReturned(first, JobState.Succeeded).WaitAsync(Bound);
    }

    [Fact(
        DisplayName = "A34: ShutdownTimeout defaults to 30 seconds, accepts zero and infinite and rejects other negatives and values above 4294967294 ms"
    )]
    public void a34_shutdown_timeout_validation()
    {
        var options = new JobsOptions();
        Assert.Equal(TimeSpan.FromSeconds(30), options.ShutdownTimeout);

        options.ShutdownTimeout = TimeSpan.Zero;
        Assert.Equal(TimeSpan.Zero, options.ShutdownTimeout);
        options.ShutdownTimeout = Timeout.InfiniteTimeSpan;
        Assert.Equal(Timeout.InfiniteTimeSpan, options.ShutdownTimeout);
        options.ShutdownTimeout = TimeSpan.FromMilliseconds(4_294_967_294);
        Assert.Equal(TimeSpan.FromMilliseconds(4_294_967_294), options.ShutdownTimeout);

        TimeSpan[] rejected =
        [
            TimeSpan.FromMilliseconds(-2),
            TimeSpan.FromSeconds(-1),
            TimeSpan.FromHours(-1),
            TimeSpan.MinValue,
            TimeSpan.FromMilliseconds(4_294_967_295),
            TimeSpan.FromDays(60),
            TimeSpan.MaxValue,
        ];
        foreach (var value in rejected)
        {
            var target = new JobsOptions();
            Assert.Throws<ArgumentOutOfRangeException>(() => target.ShutdownTimeout = value);
            Assert.Equal(TimeSpan.FromSeconds(30), target.ShutdownTimeout);
        }
    }

    // --- Surface ---

    [Fact(DisplayName = "A35: the public properties of JobRecord are exactly the twenty of today")]
    public void a35_job_record_public_properties_are_unchanged()
    {
        string[] expected =
        [
            "ArgsTypeName",
            "CancellationRequestedAt",
            "CompletedAt",
            "CreatedAt",
            "Id",
            "JobTypeName",
            "LastError",
            "LastErrorStackTrace",
            "MaxRetries",
            "NextRetryAt",
            "ParentJobId",
            "RecurringJobId",
            "RetryBaseDelaySeconds",
            "RetryCount",
            "ScheduledAt",
            "SerializedArgs",
            "ServerName",
            "StartedAt",
            "State",
            "TimeoutSeconds",
        ];

        var actual = typeof(JobRecord)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(20, actual.Length);
        Assert.Equal(expected, actual);
    }

    // --- Added after the architecture critic and the Fable review ---

    [Fact(
        DisplayName = "A36: a renewal racing a sweep ends Enqueued with the renewal false, or Processing with the new heartbeat"
    )]
    public async Task a36_a_renewal_and_a_sweep_never_disagree()
    {
        var problems = new List<string>();
        for (var i = 0; i < 100; i++)
        {
            var directory = NewDirectory();
            var renewer = Open(directory);
            var sweeper = Open(directory);
            await renewer.CreateJobAsync(Job("j"));
            var claimed = await renewer.FetchNextJobAsync("s");
            var renewAt = Now + 2 * Hour;

            var renewal = Task.Run(() => renewer.RenewClaimAsync(claimed!, renewAt));
            var sweep = Task.Run(() => sweeper.RequeueAbandonedJobsAsync(renewAt - Hour));
            await Task.WhenAll(renewal, sweep);

            var stored = await renewer.GetJobAsync("j");
            if (renewal.Result)
            {
                if (stored!.State != JobState.Processing || stored.HeartbeatAt?.Ticks != renewAt.Ticks)
                    problems.Add($"{i}: renewal true but {stored.State} with heartbeat {stored.HeartbeatAt:O}");
            }
            else if (stored!.State != JobState.Enqueued)
            {
                problems.Add($"{i}: renewal false but {stored.State}");
            }
        }

        Assert.Empty(problems);
    }

    [Fact(DisplayName = "A37: after an execution lost its claim and the job runs again, CancelAsync cancels the re-run")]
    public async Task a37_cancel_reaches_the_rerun_while_the_stale_execution_still_runs()
    {
        var (client, id) = await StartTwoExecutionsAsync();

        Assert.True(await client.CancelAsync(id));

        await _gates.Cancelled(2).WaitAsync(Bound);
        Assert.True(await _hook.UpdateReturned(id, JobState.Cancelled).WaitAsync(Bound));
        Assert.Equal(JobState.Cancelled, await StateAsync(id));
    }

    [Fact(
        DisplayName = "A37: after an execution lost its claim and the job runs again, CancelAsync cancels the re-run after the stale execution ended"
    )]
    public async Task a37_cancel_reaches_the_rerun_after_the_stale_execution_ended()
    {
        var (client, id) = await StartTwoExecutionsAsync();

        await AdvanceAsync(Quarter);
        await _gates.Cancelled(1).WaitAsync(Bound);
        await _hook.FetchStartedAfterReturns(id, 2).WaitAsync(Bound);
        Assert.True(await client.CancelAsync(id));

        await _gates.Cancelled(2).WaitAsync(Bound);
        Assert.True(await _hook.UpdateReturned(id, JobState.Cancelled).WaitAsync(Bound));
        Assert.Equal(JobState.Cancelled, await StateAsync(id));
    }

    [Fact(
        DisplayName = "A38: a renewal that finds its job Processing with no claim warns that an older server is probably writing the directory"
    )]
    public async Task a38_a_missing_claim_names_an_older_server()
    {
        var server = NewServer();
        await server.StartAsync();
        var id = await _client.EnqueueAsync<ObservingJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await ArmedAsync(1);
        var path = Path.Combine(_directory, "jobs.json");
        var text = File.ReadAllText(path);
        var stripped = Regex.Replace(text, "\"claimId\": \"[^\"]*\"", "\"claimId\": null");
        Assert.NotEqual(text, stripped);
        // Replaced by a rename, as the store writes it: the running server must never read a half-written file.
        File.WriteAllText(path + ".stripped", stripped);
        File.Move(path + ".stripped", path, overwrite: true);

        await AdvanceAsync(Quarter);
        await _gates.Cancelled(1).WaitAsync(Bound);
        await _hook.FetchStartedAfterReturns(id, 1).WaitAsync(Bound);

        var warning = Assert.Single(_logger.Warnings, text => text.Contains("older", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("server", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("directory", warning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "A39: while StopAsync waits for a running job, its claim is renewed and a sweep does not re-enqueue it")]
    public async Task a39_the_claim_is_renewed_while_stop_waits()
    {
        _options.ShutdownTimeout = Timeout.InfiniteTimeSpan;
        var server = NewServer();
        await server.StartAsync();
        var id = await _client.EnqueueAsync<BlockingJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await ArmedAsync(1);

        var stop = server.StopAsync();
        var maintenance = Maintenance(_hook);
        for (var step = 1; step <= 5; step++)
        {
            await AdvanceAsync(Quarter);
            await _hook.RenewalCompleted(step).WaitAsync(Bound);
            await maintenance.SweepAbandonedJobsAsync(Now, default);

            var stored = await _store.GetJobAsync(id);
            Assert.Equal(JobState.Processing, stored!.State);
            Assert.Equal(Now.Ticks, stored.HeartbeatAt!.Value.Ticks);
            Assert.False(stop.IsCompleted);
            await ArmedAsync(1);
        }

        _gates.Release.TrySetResult();
        await stop.WaitAsync(Bound);
        Assert.Equal(JobState.Succeeded, await StateAsync(id));
    }

    [Fact(
        DisplayName = "A40: with jobs.json and jobs.json.bak both unreadable, a copy of each is kept and the message says to repair or delete both"
    )]
    public async Task a40_two_unreadable_files_keep_two_copies()
    {
        var directory = NewDirectory();
        var path = Path.Combine(directory, "jobs.json");
        var writer = Open(directory);
        await writer.CreateJobAsync(Job("j1"));
        await writer.CreateJobAsync(Job("j2"));
        var corruptFile = Encoding.UTF8.GetBytes("corrupt jobs file");
        var corruptBackup = Encoding.UTF8.GetBytes("corrupt backup file");
        File.WriteAllBytes(path, corruptFile);
        File.WriteAllBytes(path + ".bak", corruptBackup);

        var exception = await Assert.ThrowsAsync<JobStorageCorruptedException>(() =>
            Open(directory).GetJobsByStateAsync(JobState.Enqueued)
        );

        var fileCopy = Assert.Single(Directory.GetFiles(directory, "jobs.json.corrupted-*"));
        var backupCopy = Assert.Single(Directory.GetFiles(directory, "jobs.json.bak.corrupted-*"));
        Assert.Equal(corruptFile, File.ReadAllBytes(fileCopy));
        Assert.Equal(corruptBackup, File.ReadAllBytes(backupCopy));
        Assert.Contains("both", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("repair", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("delete", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("jobs.json", exception.Message);
        Assert.Contains("jobs.json.bak", exception.Message);
    }

    // --- Helpers ---

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private string NewDirectory()
    {
        var directory = Path.Combine(_root, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(directory);
        return directory;
    }

    private FileJobStorage Open(string directory, JobsRecordingLogger? logger = null)
    {
        var store = new FileJobStorage(
            new FileStorageOptions { Directory = directory },
            logger ?? new JobsRecordingLogger(),
            _clock
        );
        _stores.Add(store);
        return store;
    }

    private JobRecord Job(string id, JobState state = JobState.Enqueued) =>
        new()
        {
            Id = id,
            JobTypeName = "Acceptance.Job, Acceptance",
            State = state,
            CreatedAt = Now,
            MaxRetries = 3,
        };

    private static RecurringJobRecord Recurring(string id) =>
        new()
        {
            Id = id,
            JobTypeName = "Acceptance.Job, Acceptance",
            CronExpression = "* * * * *",
            CreatedAt = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
        };

    private static RecurringJobRecord DueRecurring(string id)
    {
        var record = Recurring(id);
        record.JobTypeName = JobTypeResolver.GetTypeName<QuickJob>();
        record.NextExecutionAt = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        return record;
    }

    private static JobHistoryEntry Entry(string reason) =>
        new()
        {
            State = JobState.Processing,
            Timestamp = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
            Reason = reason,
        };

    private static string KeptCopyRegex(string escapedName) => "^" + escapedName + "\\.corrupted-[0-9a-f]{16}$";

    private static string[] KeptCopies(string path) =>
        Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".corrupted-*");

    private MaintenanceTask Maintenance(IJobStorage storage) => new(storage, _options, _logger, _clock);

    private JobServer NewServer(IJobCancellationSignal? signal = null, IJobStorage? storage = null)
    {
        var server = new JobServer(storage ?? _hook, _container, _options, _logger, signal, _registry, _clock);
        _servers.Add(server);
        return server;
    }

    private async Task<JobState?> StateAsync(string id) => (await _store.GetJobAsync(id))?.State;

    // Waits until the test clock carries at least this many timers (running jobs' renewals, a stop's timeout).
    private async Task ArmedAsync(int count)
    {
        var waited = Stopwatch.StartNew();
        while (_clock.Armed < count)
        {
            if (waited.Elapsed > Bound)
                throw new TimeoutException($"Expected {count} armed timers, found {_clock.Armed}.");
            await Task.Delay(1);
        }
    }

    private async Task AdvanceAsync(TimeSpan duration)
    {
        await ArmedAsync(1);
        _clock.Advance(duration);
    }

    private async Task<(string First, string Second)> ChainAsync(string parent)
    {
        var first = await _client.ContinueWithAsync<QuickJob>(parent);
        var second = await _client.ContinueWithAsync<QuickJob>(first);
        return (first, second);
    }

    private async Task AssertChainFailedAsync(string first, string second)
    {
        foreach (var id in new[] { first, second })
        {
            Assert.Equal(JobState.Failed, await StateAsync(id));
            Assert.Contains(await _store.GetJobHistoryAsync(id), entry => entry.State == JobState.Failed);
        }

        Assert.Equal(0, (await _store.GetStatisticsAsync()).AwaitingParent);
    }

    // A job one server runs, swept back into the queue and claimed again by a second worker; the first server's body is
    // still running and holds the first claim.
    private async Task<(string Id, string Continuation, JobRecord Second, JobServer Server)> StartStaleAsync<TJob>(
        IJobCancellationSignal? signal = null
    )
        where TJob : IJob
    {
        var client = new JobClient(_hook, _options, signal, _registry);
        var server = NewServer(signal: signal);
        await server.StartAsync();
        var id = await client.EnqueueAsync<TJob>();
        var continuation = await client.ContinueWithAsync<QuickJob>(id);
        await _gates.Started(1).WaitAsync(Bound);

        await Maintenance(_hook).SweepAbandonedJobsAsync(Now + 2 * Hour, default);
        var second = await _store.FetchNextJobAsync("second");
        Assert.Equal(id, second!.Id);
        Assert.NotNull(second.ClaimId);
        return (id, continuation, second, server);
    }

    // Two workers: the first runs the job, a sweep re-enqueues it, the second runs it again. Both bodies are running and
    // the first holds a claim the store no longer knows.
    private async Task<(JobClient Client, string Id)> StartTwoExecutionsAsync()
    {
        _options.WorkerCount = 2;
        var signal = new JobCancellationSignal();
        var client = new JobClient(_hook, _options, signal, _registry);
        var server = NewServer(signal: signal);
        await server.StartAsync();
        var id = await client.EnqueueAsync<ObservingJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await ArmedAsync(1);

        await Maintenance(_hook).SweepAbandonedJobsAsync(Now + 2 * Hour, default);
        await _gates.Started(2).WaitAsync(Bound);
        await ArmedAsync(2);
        return (client, id);
    }

    // Runs a job that ignores cancellation, then stops the server at its 30-second timeout on the test clock.
    private async Task<string> TimedOutStopAsync(JobServer server)
    {
        await server.StartAsync();
        var id = await _client.EnqueueAsync<BlockingJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await ArmedAsync(1);

        var stop = server.StopAsync();
        await ArmedAsync(2);
        Assert.False(stop.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(stop.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await stop.WaitAsync(Bound);
        return id;
    }
}

// Forwards every member of the store, claim methods included, and lets a test observe or interleave calls.
internal sealed class AcceptanceHookStorage(IJobStorage inner) : IJobStorage
{
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _returns = [];
    private readonly Dictionary<string, int> _fetchedAfter = [];
    private readonly List<(string Id, int Count, TaskCompletionSource Signal)> _fetchWaiters = [];
    private readonly Dictionary<int, TaskCompletionSource> _renewals = [];
    private readonly Dictionary<(string JobId, JobState State), TaskCompletionSource<bool>> _updates = [];
    private int _renewalCalls;

    public bool FetchReturnsNothing { get; set; }

    public Func<Task>? AfterGetAllRecurring { get; set; }

    public Func<Task>? AfterGetRecurring { get; set; }

    public Func<string, Task>? AfterGetContinuations { get; set; }

    // Completes when a fetch starts after the store has handed this job out that many times.
    public Task FetchStartedAfterReturns(string jobId, int count)
    {
        lock (_gate)
        {
            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_fetchedAfter.GetValueOrDefault(jobId) >= count)
                signal.TrySetResult();
            else
                _fetchWaiters.Add((jobId, count, signal));
            return signal.Task;
        }
    }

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

    public Task CreateJobAsync(JobRecord job, CancellationToken cancellationToken = default) =>
        inner.CreateJobAsync(job, cancellationToken);

    public Task<JobRecord?> GetJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        inner.GetJobAsync(jobId, cancellationToken);

    public async Task<bool> UpdateJobAsync(JobRecord job, JobState expectedState, CancellationToken cancellationToken = default)
    {
        var state = job.State;
        var applied = await inner.UpdateJobAsync(job, expectedState, cancellationToken);
        lock (_gate)
            UpdateSignal(job.Id, state).TrySetResult(applied);
        return applied;
    }

    public Task DeleteJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        inner.DeleteJobAsync(jobId, cancellationToken);

    public Task<IReadOnlyList<JobRecord>> GetJobsByStateAsync(
        JobState state,
        int skip = 0,
        int take = 50,
        CancellationToken cancellationToken = default
    ) => inner.GetJobsByStateAsync(state, skip, take, cancellationToken);

    public async Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default)
    {
        List<TaskCompletionSource> ready = [];
        lock (_gate)
        {
            foreach (var (id, count) in _returns)
                _fetchedAfter[id] = Math.Max(_fetchedAfter.GetValueOrDefault(id), count);
            foreach (var waiter in _fetchWaiters.ToList())
            {
                if (_fetchedAfter.GetValueOrDefault(waiter.Id) >= waiter.Count)
                {
                    ready.Add(waiter.Signal);
                    _fetchWaiters.Remove(waiter);
                }
            }
        }

        foreach (var signal in ready)
            signal.TrySetResult();

        if (FetchReturnsNothing)
            return null;

        var job = await inner.FetchNextJobAsync(serverName, cancellationToken);
        if (job is not null)
        {
            lock (_gate)
                _returns[job.Id] = _returns.GetValueOrDefault(job.Id) + 1;
        }

        return job;
    }

    public async Task<bool> RenewClaimAsync(JobRecord job, DateTime now, CancellationToken cancellationToken = default)
    {
        int call;
        lock (_gate)
            call = ++_renewalCalls;
        try
        {
            return await inner.RenewClaimAsync(job, now, cancellationToken);
        }
        finally
        {
            lock (_gate)
                RenewalSignal(call).TrySetResult();
        }
    }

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

    public async Task<IReadOnlyList<JobRecord>> GetContinuationsAsync(
        string parentJobId,
        CancellationToken cancellationToken = default
    )
    {
        var continuations = await inner.GetContinuationsAsync(parentJobId, cancellationToken);
        if (AfterGetContinuations is { } hook)
            await hook(parentJobId);
        return continuations;
    }

    public Task<JobStatistics> GetStatisticsAsync(CancellationToken cancellationToken = default) =>
        inner.GetStatisticsAsync(cancellationToken);

    public Task UpsertRecurringJobAsync(RecurringJobRecord recurringJob, CancellationToken cancellationToken = default) =>
        inner.UpsertRecurringJobAsync(recurringJob, cancellationToken);

    public async Task<RecurringJobRecord?> GetRecurringJobAsync(
        string recurringJobId,
        CancellationToken cancellationToken = default
    )
    {
        var record = await inner.GetRecurringJobAsync(recurringJobId, cancellationToken);
        if (AfterGetRecurring is { } hook)
        {
            AfterGetRecurring = null;
            await hook();
        }

        return record;
    }

    public async Task<IReadOnlyList<RecurringJobRecord>> GetAllRecurringJobsAsync(CancellationToken cancellationToken = default)
    {
        var records = await inner.GetAllRecurringJobsAsync(cancellationToken);
        if (AfterGetAllRecurring is { } hook)
        {
            AfterGetAllRecurring = null;
            await hook();
        }

        return records;
    }

    public Task DeleteRecurringJobAsync(string recurringJobId, CancellationToken cancellationToken = default) =>
        inner.DeleteRecurringJobAsync(recurringJobId, cancellationToken);

    public Task<bool> TryAdvanceRecurringJobAsync(
        RecurringJobRecord recurringJob,
        DateTime? expectedNextExecutionAt,
        CancellationToken cancellationToken = default
    ) => inner.TryAdvanceRecurringJobAsync(recurringJob, expectedNextExecutionAt, cancellationToken);

    public Task AddHistoryEntryAsync(string jobId, JobHistoryEntry entry, CancellationToken cancellationToken = default) =>
        inner.AddHistoryEntryAsync(jobId, entry, cancellationToken);

    public Task<IReadOnlyList<JobHistoryEntry>> GetJobHistoryAsync(string jobId, CancellationToken cancellationToken = default) =>
        inner.GetJobHistoryAsync(jobId, cancellationToken);

    public Task<int> PurgeJobsAsync(
        DateTime completedBefore,
        DateTime failedBefore,
        CancellationToken cancellationToken = default
    ) => inner.PurgeJobsAsync(completedBefore, failedBefore, cancellationToken);

    public Task<IReadOnlyList<JobRecord>> RequeueAbandonedJobsAsync(
        DateTime abandonedBefore,
        CancellationToken cancellationToken = default
    ) => inner.RequeueAbandonedJobsAsync(abandonedBefore, cancellationToken);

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
}
