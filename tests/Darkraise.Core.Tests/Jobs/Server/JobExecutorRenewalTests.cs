using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Tests.Jobs.Server;

public sealed class JobExecutorRenewalTests : IDisposable
{
    private const string OlderServer =
        " The stored record is Processing with no claim: a server older than the claim change is probably writing this directory.";

    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise_executor_renewal_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly ManualClock _clock = new();
    private readonly FileJobStorage _storage;
    private readonly RenewalProbeStorage _probe;
    private readonly JobsOptions _options = new()
    {
        MaxRetries = 3,
        JobTimeout = TimeSpan.FromMinutes(5),
        AbandonedJobTimeout = TimeSpan.FromHours(1),
    };
    private readonly JobsRecordingLogger _logger = new();
    private readonly JobCancellationSignal _signal = new();
    private readonly Bodies _bodies = new();
    private readonly JobClient _client;
    private int _renewals;

    public JobExecutorRenewalTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _directory }, null, _clock);
        _probe = new RenewalProbeStorage(_storage);
        _client = new JobClient(_probe, _options, _signal);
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

    public sealed class Body(bool observesToken)
    {
        private int _runs;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }
        public int Runs => Volatile.Read(ref _runs);

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _runs);
            Token = cancellationToken;
            Started.TrySetResult();
            try
            {
                if (observesToken)
                    await Release.Task.WaitAsync(cancellationToken);
                else
                    await Release.Task;
            }
            finally
            {
                Ended.TrySetResult();
            }
        }
    }

    public sealed class Bodies
    {
        private readonly ConcurrentQueue<Body> _queue = new();

        public Body Add(bool observesToken)
        {
            var body = new Body(observesToken);
            _queue.Enqueue(body);
            return body;
        }

        public Body Next() => _queue.TryDequeue(out var body) ? body : throw new InvalidOperationException("No body queued.");
    }

    public sealed class QueuedJob(Bodies bodies) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) =>
            bodies.Next().RunAsync(cancellationToken);
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private static string LostClaim(string jobId) =>
        $"Job {jobId} lost its claim; this execution is cancelled and writes no outcome.";

    private JobExecutor Executor()
    {
        var container = new ServiceContainer();
        container.AddSingleton(_bodies);
        container.AddJobs().UseStorage(_probe).AddJob<QueuedJob>();
        return new JobExecutor(
            container,
            _probe,
            _options,
            _logger,
            container.GetRequiredService<JobRegistry>(),
            _signal,
            _clock
        );
    }

    private async Task<JobRecord> FetchAsync(string id)
    {
        var fetched = await _probe.FetchNextJobAsync("server");
        Assert.NotNull(fetched);
        Assert.Equal(id, fetched.Id);
        return fetched;
    }

    private async Task<JobRecord> EnqueueAndFetchAsync() => await FetchAsync(await _client.EnqueueAsync<QueuedJob>());

    private async Task<JobRecord> StoredAsync(string id)
    {
        var stored = await _storage.GetJobAsync(id);
        Assert.NotNull(stored);
        return stored;
    }

    private async Task AdvanceOneIntervalAsync()
    {
        await _clock.AdvanceWhenArmedAsync(Interval);
        await _probe.RenewalCompleted(++_renewals);
    }

    private Task WaitArmedAsync() => _clock.AdvanceWhenArmedAsync(TimeSpan.Zero);

    [Fact]
    public async Task A_long_body_runs_exactly_once()
    {
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var maintenance = new MaintenanceTask(_storage, _options, _logger, _clock);
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;

        for (var interval = 0; interval < 12; interval++)
        {
            await AdvanceOneIntervalAsync();
            await maintenance.SweepAbandonedJobsAsync(Now, CancellationToken.None);
            Assert.Null(await _storage.FetchNextJobAsync("server-2"));
        }
        body.Release.SetResult();
        await run;

        Assert.Equal(1, body.Runs);
        Assert.Equal(JobState.Succeeded, (await StoredAsync(job.Id)).State);
    }

    [Fact]
    public async Task A_timeout_beyond_the_delay_limit_still_completes_the_job()
    {
        _options.AbandonedJobTimeout = TimeSpan.MaxValue;
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;

        body.Release.SetResult();
        await run;

        Assert.Equal(1, body.Runs);
        Assert.Equal(JobState.Succeeded, (await StoredAsync(job.Id)).State);
    }

    [Fact]
    public async Task A_lost_claim_cancels_the_body_and_writes_nothing()
    {
        var body = _bodies.Add(observesToken: true);
        var parentId = await _client.EnqueueAsync<QueuedJob>();
        var continuationId = await _client.ContinueWithAsync<QueuedJob>(parentId);
        var job = await FetchAsync(parentId);
        var history = await _storage.GetJobHistoryAsync(parentId);
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;

        Assert.Single(await _storage.RequeueAbandonedJobsAsync(DateTime.MaxValue));
        await AdvanceOneIntervalAsync();
        await run;

        Assert.True(body.Token.IsCancellationRequested);
        Assert.Equal(JobState.Enqueued, (await StoredAsync(parentId)).State);
        Assert.Equal(
            history.Select(entry => (entry.State, entry.Reason)),
            (await _storage.GetJobHistoryAsync(parentId)).Select(entry => (entry.State, entry.Reason))
        );
        Assert.Equal(JobState.AwaitingParent, (await StoredAsync(continuationId)).State);
        Assert.Single(_logger.Warnings, warning => warning == LostClaim(parentId));
    }

    [Fact]
    public async Task A_renewal_that_throws_is_tried_again()
    {
        var calls = 0;
        _probe.OnRenew = (job, now, cancellationToken) =>
            Interlocked.Increment(ref calls) == 1
                ? throw new IOException("The store is busy.")
                : _storage.RenewClaimAsync(job, now, cancellationToken);
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;

        await AdvanceOneIntervalAsync();
        await AdvanceOneIntervalAsync();

        Assert.Equal(Now, (await StoredAsync(job.Id)).HeartbeatAt);
        Assert.False(body.Ended.Task.IsCompleted);
        Assert.DoesNotContain(_logger.Warnings, warning => warning.StartsWith(LostClaim(job.Id), StringComparison.Ordinal));
        body.Release.SetResult();
        await run;
        Assert.Equal(JobState.Succeeded, (await StoredAsync(job.Id)).State);
    }

    [Fact]
    public async Task No_renewal_runs_when_the_timeout_is_infinite()
    {
        _options.AbandonedJobTimeout = Timeout.InfiniteTimeSpan;
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;

        Assert.Equal(0, _clock.Armed);
        body.Release.SetResult();
        await run;

        Assert.Equal(JobState.Succeeded, (await StoredAsync(job.Id)).State);
        Assert.False(_probe.RenewalCompleted(1).IsCompleted);
    }

    [Fact]
    public async Task A_one_tick_timeout_renews_at_most_every_millisecond()
    {
        _options.AbandonedJobTimeout = TimeSpan.FromTicks(1);
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        try
        {
            await body.Started.Task;
            var firstRenewal = _probe.RenewalCompleted(1);

            await Task.WhenAny(firstRenewal, _clock.AdvanceWhenArmedAsync(TimeSpan.Zero)).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(firstRenewal.IsCompleted);
            _clock.Advance(TimeSpan.FromMilliseconds(1));
            await firstRenewal.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            body.Release.TrySetResult();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal(JobState.Succeeded, (await StoredAsync(job.Id)).State);
    }

    [Fact]
    public async Task Cancelling_a_running_job_still_ends_it_cancelled()
    {
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;

        var cancelled = await _client.CancelAsync(job.Id);
        await run;

        Assert.True(cancelled);
        Assert.Equal(JobState.Cancelled, (await StoredAsync(job.Id)).State);
        Assert.Equal("Cancelled by request", (await _storage.GetJobHistoryAsync(job.Id))[^1].Reason);
    }

    [Fact]
    public async Task Deleting_a_running_job_cancels_its_local_body()
    {
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;

        Assert.True(await _client.DeleteAsync(job.Id));
        Assert.True(body.Token.IsCancellationRequested);
        await run.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(JobState.Deleted, (await StoredAsync(job.Id)).State);
        Assert.Contains((LogLevel.Information, $"Job {job.Id} stopped after being deleted"), _logger.Entries);
        Assert.Empty(_logger.Warnings);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Message == $"Job {job.Id} cancelled by request");
    }

    [Fact]
    public async Task A_lost_claim_is_warned_when_the_describing_read_throws()
    {
        _probe.OnRenew = (_, _, _) => Task.FromResult(false);
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;
        _probe.OnGet = _ => throw new IOException("disk");

        await AdvanceOneIntervalAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Single(
            _logger.Warnings,
            warning =>
                warning.StartsWith(LostClaim(job.Id), StringComparison.Ordinal)
                && warning.EndsWith(" Reading the job to describe it failed: disk", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(
            _logger.Entries,
            entry => entry.Level == LogLevel.Error && entry.Message.StartsWith($"Job {job.Id} failed", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Cancel_reaches_the_rerun_after_the_stale_execution_ended()
    {
        var first = _bodies.Add(observesToken: false);
        var second = _bodies.Add(observesToken: true);
        var stale = await EnqueueAndFetchAsync();
        var executor = Executor();
        var firstRun = executor.ExecuteAsync(stale, CancellationToken.None);
        await first.Started.Task;
        Assert.Single(await _storage.RequeueAbandonedJobsAsync(DateTime.MaxValue));
        await AdvanceOneIntervalAsync();

        var secondRun = executor.ExecuteAsync(await FetchAsync(stale.Id), CancellationToken.None);
        await second.Started.Task;
        first.Release.SetResult();
        await firstRun;
        Assert.True(await _client.CancelAsync(stale.Id));
        await secondRun.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(second.Token.IsCancellationRequested);
        Assert.Equal(JobState.Cancelled, (await StoredAsync(stale.Id)).State);
    }

    [Fact]
    public async Task A_claimless_Processing_record_names_an_older_server()
    {
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;
        await WaitArmedAsync();

        var path = Path.Combine(_directory, "jobs.json");
        var text = await File.ReadAllTextAsync(path);
        Assert.Contains("\"claimId\"", text);
        var claimless = Regex.Replace(text, """,\s*"(claimId|heartbeatAt)"\s*:\s*("[^"]*"|null)""", "");
        Assert.DoesNotContain("\"claimId\"", claimless);
        Assert.DoesNotContain("\"heartbeatAt\"", claimless);
        await File.WriteAllTextAsync(path, claimless, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await AdvanceOneIntervalAsync();
        await run;

        Assert.Single(
            _logger.Warnings,
            warning =>
                warning.StartsWith(LostClaim(job.Id), StringComparison.Ordinal)
                && warning.EndsWith(OlderServer, StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task A_renewal_result_after_the_stop_is_ignored()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _probe.OnRenew = async (_, _, cancellationToken) =>
        {
            held.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException) { }
            return false;
        };
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task;

        await _clock.AdvanceWhenArmedAsync(Interval);
        await held.Task;
        body.Release.SetResult();
        await run;

        Assert.Equal(JobState.Succeeded, (await StoredAsync(job.Id)).State);
        Assert.DoesNotContain(_logger.Warnings, warning => warning.StartsWith(LostClaim(job.Id), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Renewal_outlives_the_shutdown_token_and_stops_at_the_abandon_token()
    {
        var body = _bodies.Add(observesToken: false);
        var job = await EnqueueAndFetchAsync();
        using var shutdown = new CancellationTokenSource();
        using var abandon = new CancellationTokenSource();
        var run = Executor().ExecuteAsync(job, shutdown.Token, abandon.Token);
        await body.Started.Task;

        await shutdown.CancelAsync();
        await AdvanceOneIntervalAsync();
        var renewedAt = Now;
        Assert.Equal(renewedAt, (await StoredAsync(job.Id)).HeartbeatAt);

        await WaitArmedAsync();
        await abandon.CancelAsync();
        await _clock.WaitUntilDisarmedAsync();
        _clock.Advance(Interval);
        _clock.Advance(Interval);
        Assert.False(_probe.RenewalCompleted(2).IsCompleted);
        Assert.Equal(renewedAt, (await StoredAsync(job.Id)).HeartbeatAt);

        body.Release.SetResult();
        await run;
    }
}
