using System.Diagnostics;
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Server;

public sealed class JobServerShutdownTests : IDisposable
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise_shutdown_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly ManualClock _clock = new();
    private readonly FileJobStorage _storage;
    private readonly RenewalProbeStorage _probe;
    private readonly JobsRecordingLogger _logger = new();
    private readonly Gates _gates = new();
    private readonly JobsOptions _options = new()
    {
        WorkerCount = 2,
        PollingInterval = TimeSpan.FromMilliseconds(10),
        ShutdownTimeout = TimeSpan.FromSeconds(30),
        AbandonedJobTimeout = TimeSpan.FromHours(1),
        AbandonedJobSweepInterval = TimeSpan.FromDays(1),
        ServerName = "server",
    };
    private readonly ServiceContainer _container = new();
    private readonly JobRegistry _registry;
    private readonly JobClient _client;

    public JobServerShutdownTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _directory }, null, _clock);
        _probe = new RenewalProbeStorage(_storage);
        _container.AddSingleton(_gates);
        _container.AddJobs().UseStorage(_probe).AddJob<IgnoringJob>().AddJob<ObservingJob>().AddJob<QuickJob>();
        _registry = _container.GetRequiredService<JobRegistry>();
        _client = new JobClient(_probe, _options, null, _registry);
    }

    public void Dispose()
    {
        _gates.Release.TrySetResult();
        _storage.Dispose();
        try
        {
            Directory.Delete(_directory, true);
        }
        catch { }
    }

    public sealed class Gates
    {
        private readonly object _lock = new();
        private readonly Dictionary<int, TaskCompletionSource> _started = [];
        private int _count;

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource QuickStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void SignalStarted()
        {
            lock (_lock)
                Signal(++_count).TrySetResult();
        }

        public Task Started(int count)
        {
            lock (_lock)
                return Signal(count).Task;
        }

        private TaskCompletionSource Signal(int count)
        {
            if (!_started.TryGetValue(count, out var signal))
            {
                signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _started[count] = signal;
            }
            return signal;
        }
    }

    public sealed class IgnoringJob(Gates gates) : IJob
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
            gates.SignalStarted();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
    }

    public sealed class QuickJob(Gates gates) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            gates.QuickStarted.TrySetResult();
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Stop_returns_at_the_timeout_when_a_job_ignores_cancellation()
    {
        var server = Server();
        var id = await TimedOutStopAsync(server);

        Assert.Equal(JobState.Processing, await StateAsync(id));
        Assert.Single(_logger.Warnings, w => w == ShutdownWarning(id));
        Assert.False(server.IsRunning);

        _gates.Release.TrySetResult();
        Assert.True(await _probe.UpdateReturned(id, JobState.Succeeded).WaitAsync(Bound));
    }

    [Fact]
    public async Task A_zero_timeout_stop_returns_without_waiting()
    {
        _options.ShutdownTimeout = TimeSpan.Zero;
        var server = Server();
        await server.StartAsync();
        var id = await _client.EnqueueAsync<IgnoringJob>();
        await _gates.Started(1).WaitAsync(Bound);
        var elapsed = _clock.Elapsed;

        await server.StopAsync().WaitAsync(Bound);

        Assert.Equal(elapsed, _clock.Elapsed);
        Assert.Equal(JobState.Processing, await StateAsync(id));
        Assert.Single(
            _logger.Warnings,
            w =>
                w
                == $"Job {id} was still running when the shutdown timeout of 0s passed; it stays Processing until the abandoned-job sweep re-enqueues it."
        );
        _gates.Release.TrySetResult();
        Assert.True(await _probe.UpdateReturned(id, JobState.Succeeded).WaitAsync(Bound));
    }

    [Fact]
    public async Task Stop_returns_early_when_jobs_observe_cancellation()
    {
        var server = Server();
        await server.StartAsync();
        var first = await _client.EnqueueAsync<ObservingJob>();
        var second = await _client.EnqueueAsync<ObservingJob>();
        await _gates.Started(2).WaitAsync(Bound);
        var elapsed = _clock.Elapsed;

        await server.StopAsync().WaitAsync(Bound);

        Assert.Equal(elapsed, _clock.Elapsed);
        foreach (var id in new[] { first, second })
        {
            Assert.Equal(JobState.Enqueued, await StateAsync(id));
            Assert.Contains(await _storage.GetJobHistoryAsync(id), h => h.Reason == "Re-enqueued due to server shutdown");
        }
    }

    [Fact]
    public async Task An_abandoned_job_is_swept_and_its_late_return_changes_nothing()
    {
        var id = await TimedOutStopAsync(Server());

        _clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        await Maintenance().SweepAbandonedJobsAsync(_clock.GetUtcNow().UtcDateTime, default);
        Assert.Equal(JobState.Enqueued, await StateAsync(id));

        _gates.Release.TrySetResult();
        Assert.False(await _probe.UpdateReturned(id, JobState.Succeeded).WaitAsync(Bound));
        await _logger
            .WarningLogged($"Job {id}: the store refused the transition to Succeeded; another party owns the job.")
            .WaitAsync(Bound);

        Assert.Equal(JobState.Enqueued, await StateAsync(id));
        Assert.DoesNotContain(await _storage.GetJobHistoryAsync(id), h => h.State == JobState.Succeeded);
    }

    [Fact]
    public async Task Start_after_a_timed_out_stop_runs_new_jobs()
    {
        var server = Server();
        var first = await TimedOutStopAsync(server);

        await server.StartAsync();
        var newId = await _client.EnqueueAsync<QuickJob>();
        await _gates.QuickStarted.Task.WaitAsync(Bound);

        Assert.True(await _probe.UpdateReturned(newId, JobState.Succeeded).WaitAsync(Bound));
        Assert.Equal(JobState.Succeeded, await StateAsync(newId));

        await server.StopAsync().WaitAsync(Bound);
        _gates.Release.TrySetResult();
        Assert.True(await _probe.UpdateReturned(first, JobState.Succeeded).WaitAsync(Bound));
    }

    [Fact]
    public async Task The_claim_is_renewed_while_stop_waits()
    {
        _options.ShutdownTimeout = Timeout.InfiniteTimeSpan;
        var server = Server();
        await server.StartAsync();
        var id = await _client.EnqueueAsync<IgnoringJob>();
        await _gates.Started(1).WaitAsync(Bound);

        var stop = server.StopAsync();
        var maintenance = Maintenance();
        for (var n = 1; n <= 5; n++)
        {
            await _clock.AdvanceWhenArmedAsync(TimeSpan.FromMinutes(15));
            await _probe.RenewalCompleted(n).WaitAsync(Bound);
            await maintenance.SweepAbandonedJobsAsync(_clock.GetUtcNow().UtcDateTime, default);
            Assert.Equal(JobState.Processing, await StateAsync(id));
        }

        _gates.Release.TrySetResult();
        await stop.WaitAsync(Bound);
        Assert.Equal(JobState.Succeeded, await StateAsync(id));
    }

    [Theory]
    [InlineData(nameof(IJobStorage.FetchNextJobAsync))]
    [InlineData(nameof(IJobStorage.FetchAndEnqueueDueScheduledJobsAsync))]
    [InlineData(nameof(IJobStorage.GetAllRecurringJobsAsync))]
    public async Task Start_returns_while_a_loop_store_call_blocks_and_a_stop_completes_after_it(string blockedCall)
    {
        using var gate = new ManualResetEventSlim();
        var blocking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Action block = () =>
        {
            blocking.TrySetResult();
            gate.Wait();
        };
        SetBlockingHook(blockedCall, block);
        var server = Server();
        var start = Task.Run(() => server.StartAsync());
        try
        {
            await start.WaitAsync(Bound);
            await blocking.Task.WaitAsync(Bound);

            var stop = await Task.Run<Task>(() => server.StopAsync()).WaitAsync(Bound);
            Assert.False(stop.IsCompleted);
            gate.Set();
            await stop.WaitAsync(Bound);
            Assert.False(server.IsRunning);
        }
        finally
        {
            SetBlockingHook(blockedCall, null);
            gate.Set();
            // Cleanup failures must not replace the assertion that ended the try.
            try
            {
                await start.WaitAsync(Bound);
                await server.StopAsync().WaitAsync(Bound);
            }
            catch (Exception) { }
        }
    }

    private void SetBlockingHook(string blockedCall, Action? hook)
    {
        switch (blockedCall)
        {
            case nameof(IJobStorage.FetchNextJobAsync):
                _probe.OnFetch = hook;
                break;
            case nameof(IJobStorage.FetchAndEnqueueDueScheduledJobsAsync):
                _probe.OnScheduledFetch = hook;
                break;
            case nameof(IJobStorage.GetAllRecurringJobsAsync):
                _probe.OnRecurringRead = hook;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(blockedCall), blockedCall, null);
        }
    }

    private const string StartRefused =
        "The job server is stopping or its start token was cancelled; await StopAsync before starting it again.";

    // Starts the server under a token, runs an ignoring job, and cancels the token.
    private async Task<JobServer> CancelledStartAsync()
    {
        var server = Server();
        using var start = new CancellationTokenSource();
        await server.StartAsync(start.Token);
        await _client.EnqueueAsync<IgnoringJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await WaitForArmedAsync(1);
        await start.CancelAsync();
        return server;
    }

    [Fact]
    public async Task Stop_after_a_cancelled_start_token_waits_and_the_server_restarts()
    {
        var server = await CancelledStartAsync();

        var stop = server.StopAsync();
        await WaitForArmedAsync(2);
        Assert.False(stop.IsCompleted);
        _clock.Advance(_options.ShutdownTimeout);
        await stop.WaitAsync(Bound);

        await server.StartAsync();
        await _client.EnqueueAsync<QuickJob>();
        await _gates.QuickStarted.Task.WaitAsync(Bound);
        Assert.True(server.IsRunning);
        await server.StopAsync().WaitAsync(Bound);
    }

    [Fact]
    public async Task Concurrent_stops_share_one_stop()
    {
        var server = await CancelledStartAsync();

        var first = server.StopAsync();
        var second = server.StopAsync();
        Assert.Same(first, second);
        await WaitForArmedAsync(2);
        Assert.False(first.IsCompleted);
        _clock.Advance(_options.ShutdownTimeout);
        await first.WaitAsync(Bound);
        await second.WaitAsync(Bound);

        Assert.Single(_logger.Entries, entry => entry.Message == "Job server stopping...");
    }

    [Fact]
    public async Task Start_during_an_unfinished_stop_throws()
    {
        var running = Server();
        await running.StartAsync();
        Assert.True(running.StartAsync().IsCompletedSuccessfully);
        await _client.EnqueueAsync<IgnoringJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await WaitForArmedAsync(1);

        var stop = running.StopAsync();
        var duringStop = Assert.Throws<InvalidOperationException>(() =>
        {
            _ = running.StartAsync();
        });
        Assert.Equal(StartRefused, duringStop.Message);
        await WaitForArmedAsync(2);
        _clock.Advance(_options.ShutdownTimeout);
        await stop.WaitAsync(Bound);

        var cancelled = Server();
        using var start = new CancellationTokenSource();
        await cancelled.StartAsync(start.Token);
        await start.CancelAsync();
        var afterCancel = Assert.Throws<InvalidOperationException>(() =>
        {
            _ = cancelled.StartAsync();
        });
        Assert.Equal(StartRefused, afterCancel.Message);
        await cancelled.StopAsync().WaitAsync(Bound);
    }

    [Fact]
    public async Task A_start_that_throws_can_be_started_again()
    {
        var server = new JobServer(_probe, new FailingOnceScopeFactory(_container), _options, _logger);

        var failed = Assert.Throws<InvalidOperationException>(() =>
        {
            _ = server.StartAsync();
        });
        Assert.Equal(FailingOnceScopeFactory.Message, failed.Message);
        Assert.False(server.IsRunning);
        Assert.True(server.StopAsync().IsCompletedSuccessfully);

        var id = await _client.EnqueueAsync<QuickJob>();
        await Task.Delay(200);
        Assert.Equal(JobState.Enqueued, await StateAsync(id));
        Assert.False(_gates.QuickStarted.Task.IsCompleted);

        await server.StartAsync();
        Assert.True(server.IsRunning);
        await _gates.QuickStarted.Task.WaitAsync(Bound);
        await server.StopAsync().WaitAsync(Bound);
    }

    [Fact]
    public async Task A_start_whose_start_line_throws_publishes_nothing()
    {
        var server = Server();
        _logger.ThrowOnce = "Job server started with 2 workers (server: server)";
        try
        {
            var failed = Assert.Throws<InvalidOperationException>(() =>
            {
                _ = server.StartAsync();
            });
            Assert.Equal("The log sink failed.", failed.Message);
            Assert.False(server.IsRunning);
            Assert.True(server.StopAsync().IsCompletedSuccessfully);

            var id = await _client.EnqueueAsync<QuickJob>();
            await Task.Delay(200);
            Assert.Equal(JobState.Enqueued, await StateAsync(id));
            Assert.False(_gates.QuickStarted.Task.IsCompleted);

            await server.StartAsync();
            Assert.True(await _probe.UpdateReturned(id, JobState.Succeeded).WaitAsync(Bound));
            // The executor writes the Succeeded history entry after the update: the stop waits for it.
            await server.StopAsync().WaitAsync(Bound);
            Assert.Single(await _storage.GetJobHistoryAsync(id), entry => entry.State == JobState.Succeeded);
        }
        finally
        {
            await server.StopAsync().WaitAsync(Bound);
        }
    }

    [Fact]
    public async Task Second_start_on_a_running_server_is_a_no_op()
    {
        var server = Server();
        await server.StartAsync();
        try
        {
            Assert.True(server.StartAsync().IsCompletedSuccessfully);
            Assert.Single(_logger.Entries, entry => entry.Message.StartsWith("Job server started", StringComparison.Ordinal));

            var id = await _client.EnqueueAsync<QuickJob>();
            Assert.True(await _probe.UpdateReturned(id, JobState.Succeeded).WaitAsync(Bound));
            await server.StopAsync().WaitAsync(Bound);
            Assert.Single(await _storage.GetJobHistoryAsync(id), entry => entry.State == JobState.Succeeded);
        }
        finally
        {
            await server.StopAsync().WaitAsync(Bound);
        }
    }

    [Fact]
    public async Task Stop_during_start_waits_for_the_start_and_stops_the_server()
    {
        var server = Server();
        Task? stop = null;
        var stopReturned = 0;
        var completedAtReturn = false;
        var returnedDuringStart = false;
        Thread? stopper = null;
        server.StartingForTest = () =>
        {
            stopper = new Thread(() =>
            {
                var task = server.StopAsync();
                completedAtReturn = task.IsCompleted;
                stop = task;
                Volatile.Write(ref stopReturned, 1);
            })
            {
                IsBackground = true,
            };
            stopper.Start();
            var waited = Stopwatch.StartNew();
            while (
                Volatile.Read(ref stopReturned) == 0
                && (stopper.ThreadState & System.Threading.ThreadState.WaitSleepJoin) == 0
                && waited.Elapsed < TimeSpan.FromSeconds(1)
            )
            {
                Thread.Yield();
            }
            returnedDuringStart = Volatile.Read(ref stopReturned) == 1;
        };
        try
        {
            await server.StartAsync();
            Assert.True(stopper!.Join(Bound));
            Assert.False(returnedDuringStart && completedAtReturn);

            await stop!.WaitAsync(Bound);
            Assert.False(server.IsRunning);
        }
        finally
        {
            server.StartingForTest = null;
            await server.StopAsync().WaitAsync(Bound);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_during_dispose_throws_and_a_second_dispose_waits(bool asynchronous)
    {
        var server = Server();
        await server.StartAsync();
        await _client.EnqueueAsync<IgnoringJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await WaitForArmedAsync(1);

        Thread? disposer = null;
        Task? first = null;
        if (asynchronous)
        {
            first = server.DisposeAsync().AsTask();
        }
        else
        {
            disposer = new Thread(server.Dispose) { IsBackground = true };
            disposer.Start();
        }
        await WaitForArmedAsync(2);

        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = server.StartAsync();
        });
        var second = asynchronous ? server.DisposeAsync().AsTask() : null;
        if (second is not null)
            Assert.False(second.IsCompleted);

        _clock.Advance(_options.ShutdownTimeout);
        _gates.Release.TrySetResult();
        if (first is not null)
            await first.WaitAsync(Bound);
        if (second is not null)
            await second.WaitAsync(Bound);
        if (disposer is not null)
            Assert.True(disposer.Join(Bound));
        Assert.False(server.IsRunning);
    }

    [Fact]
    public async Task A_stop_that_throws_lets_the_server_start_again()
    {
        var server = Server();
        await server.StartAsync();
        _logger.ThrowOnce = "Job server stopping...";

        await Assert.ThrowsAsync<InvalidOperationException>(() => server.StopAsync().WaitAsync(Bound));
        Assert.False(server.IsRunning);

        await server.StartAsync();
        await _client.EnqueueAsync<QuickJob>();
        await _gates.QuickStarted.Task.WaitAsync(Bound);
        await server.StopAsync().WaitAsync(Bound);
    }

    [Fact]
    public async Task A_stop_that_throws_stops_renewing_the_running_claim()
    {
        var server = Server();
        await server.StartAsync();
        await _client.EnqueueAsync<IgnoringJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await WaitForArmedAsync(1);
        _logger.ThrowOnce = "Job server stopping...";

        await Assert.ThrowsAsync<InvalidOperationException>(() => server.StopAsync().WaitAsync(Bound));

        var waited = Stopwatch.StartNew();
        while (_clock.Armed > 0 && waited.Elapsed < TimeSpan.FromSeconds(3))
            await Task.Delay(1);
        Assert.Equal(0, _clock.Armed);
    }

    private sealed class FailingOnceScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public const string Message = "The first scope cannot be created.";

        private int _calls;

        public IServiceScope CreateScope() =>
            Interlocked.Increment(ref _calls) == 1 ? throw new InvalidOperationException(Message) : inner.CreateScope();
    }

    private JobServer Server() => new(_probe, _container, _options, _logger, null, _registry, _clock);

    private MaintenanceTask Maintenance() => new(_probe, _options, _logger, _clock);

    private static string ShutdownWarning(string id) =>
        $"Job {id} was still running when the shutdown timeout of 30s passed; it stays Processing until the abandoned-job sweep re-enqueues it.";

    // Starts the server, runs an ignoring job, and stops the server at its 30-second timeout.
    private async Task<string> TimedOutStopAsync(JobServer server)
    {
        await server.StartAsync();
        var id = await _client.EnqueueAsync<IgnoringJob>();
        await _gates.Started(1).WaitAsync(Bound);
        await WaitForArmedAsync(1);

        var stop = server.StopAsync();
        await WaitForArmedAsync(2);
        _clock.Advance(TimeSpan.FromSeconds(30));
        await stop.WaitAsync(Bound);
        return id;
    }

    private async Task<JobState?> StateAsync(string id) => (await _storage.GetJobAsync(id))?.State;

    // The clock carries the running jobs' renewal timers and the stop's timeout, so AdvanceWhenArmedAsync cannot tell
    // them apart: wait for the count the test names.
    private async Task WaitForArmedAsync(int count)
    {
        var waited = Stopwatch.StartNew();
        while (_clock.Armed < count)
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(3))
                throw new TimeoutException($"Expected {count} armed timers, found {_clock.Armed}.");
            await Task.Delay(1);
        }
    }
}
