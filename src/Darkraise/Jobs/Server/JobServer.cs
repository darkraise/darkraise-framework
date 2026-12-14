using System.Globalization;
using Darkraise.DependencyInjection;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Jobs.Server;

/// <summary>
/// Background job server that orchestrates workers, schedulers, and maintenance.
/// </summary>
public sealed class JobServer : IJobServer
{
    private const int ScanPageSize = 200;
    private static readonly JobState[] ScannedStates =
    [
        JobState.Enqueued,
        JobState.Scheduled,
        JobState.AwaitingParent,
        JobState.Failed,
    ];

    private readonly IJobStorage _storage;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly JobsOptions _options;
    private readonly ISimpleLogger? _logger;
    private readonly IJobCancellationSignal? _cancellationSignal;
    private readonly JobRegistry? _registry;
    private readonly TimeProvider _timeProvider = TimeProvider.System;

    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _abandonCts;
    private JobWorker[]? _workers;
    private ScheduledJobPoller? _scheduledPoller;
    private RecurringJobScheduler? _recurringScheduler;
    private MaintenanceTask? _maintenanceTask;
    private Task? _scanTask;
    private readonly Lock _stateGate = new();
    private Task? _stopTask;
    private bool _disposed;
    private bool _starting;

    /// <summary>
    /// Creates a new job server.
    /// </summary>
    /// <param name="storage">The job storage.</param>
    /// <param name="scopeFactory">The service scope factory for creating per-job scopes.</param>
    /// <param name="options">The jobs options.</param>
    /// <param name="logger">Optional logger.</param>
    /// <param name="cancellationSignal">Optional process-local cancellation signal.</param>
    public JobServer(
        IJobStorage storage,
        IServiceScopeFactory scopeFactory,
        JobsOptions options,
        ISimpleLogger? logger = null,
        IJobCancellationSignal? cancellationSignal = null
    )
    {
        _storage = storage;
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
        _cancellationSignal = cancellationSignal;
    }

    internal JobServer(
        IJobStorage storage,
        IServiceScopeFactory scopeFactory,
        JobsOptions options,
        ISimpleLogger? logger,
        IJobCancellationSignal? cancellationSignal,
        JobRegistry registry
    )
        : this(storage, scopeFactory, options, logger, cancellationSignal, registry, TimeProvider.System) { }

    internal JobServer(
        IJobStorage storage,
        IServiceScopeFactory scopeFactory,
        JobsOptions options,
        ISimpleLogger? logger,
        IJobCancellationSignal? cancellationSignal,
        JobRegistry registry,
        TimeProvider timeProvider
    )
        : this(storage, scopeFactory, options, logger, cancellationSignal)
    {
        _registry = registry;
        _timeProvider = timeProvider;
    }

    internal Action? StartingForTest { get; set; }

    /// <inheritdoc />
    public bool IsRunning => _cts is not null && !_cts.IsCancellationRequested;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        CancellationTokenSource? failedCts = null;
        CancellationTokenSource? failedAbandonCts = null;
        try
        {
            lock (_stateGate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (_stopTask is not null || _cts is { IsCancellationRequested: true })
                {
                    throw new InvalidOperationException(
                        "The job server is stopping or its start token was cancelled; await StopAsync before starting it again."
                    );
                }

                if (_starting)
                    return Task.CompletedTask;

                var registry = _registry ?? ReadRegistry();
                var executor = new JobExecutor(
                    _scopeFactory,
                    _storage,
                    _options,
                    _logger,
                    registry,
                    _cancellationSignal,
                    _timeProvider
                );

                StartingForTest?.Invoke();
                _starting = true;
                try
                {
                    StartLoops(registry, executor, cancellationToken);
                }
                catch
                {
                    failedCts = _cts;
                    failedAbandonCts = _abandonCts;
                    _cts = null;
                    _abandonCts = null;
                    _workers = null;
                    _scheduledPoller = null;
                    _recurringScheduler = null;
                    _maintenanceTask = null;
                    _scanTask = null;
                    _starting = false;
                    throw;
                }
            }
        }
        catch
        {
            // Outside the lock: a cancellation callback must not run while the state gate is held.
            failedCts?.Cancel();
            failedAbandonCts?.Cancel();
            // The loops hold only the tokens, which stay cancelled after a dispose; disposing unregisters the
            // linked source from the caller's token, which would otherwise keep it for every failed start.
            failedCts?.Dispose();
            failedAbandonCts?.Dispose();
            throw;
        }

        return Task.CompletedTask;
    }

    private void StartLoops(JobRegistry registry, JobExecutor executor, CancellationToken cancellationToken)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _abandonCts = new CancellationTokenSource();
        var token = _cts.Token;
        var abandonToken = _abandonCts.Token;

        // Start workers
        _workers = new JobWorker[_options.WorkerCount];
        for (var i = 0; i < _options.WorkerCount; i++)
        {
            _workers[i] = new JobWorker(i, _storage, executor, _options, _logger);
            _workers[i].Start(token, abandonToken);
        }

        _scanTask = Task.Run(() => ReportUnregisteredAsync(registry, token), CancellationToken.None);

        // Start scheduled job poller
        _scheduledPoller = new ScheduledJobPoller(_storage, _options, _logger);
        _scheduledPoller.Start(token);

        // Start recurring job scheduler
        _recurringScheduler = new RecurringJobScheduler(_storage, _options, _logger, registry);
        _recurringScheduler.Start(token);

        // Start maintenance
        _maintenanceTask = new MaintenanceTask(_storage, _options, _logger, _timeProvider);
        _maintenanceTask.Start(token);

        _logger?.Information($"Job server started with {_options.WorkerCount} workers (server: {_options.ServerName})");
    }

    private async Task ReportUnregisteredAsync(JobRegistry registry, CancellationToken cancellationToken)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var state in ScannedStates)
            {
                for (var skip = 0; ; skip += ScanPageSize)
                {
                    var page = await _storage.GetJobsByStateAsync(state, skip, ScanPageSize, cancellationToken);
                    foreach (var job in page)
                    {
                        if (state != JobState.Failed || job.NextRetryAt is not null)
                            Report(job.JobTypeName);
                    }

                    if (page.Count < ScanPageSize)
                        break;
                }
            }

            foreach (var recurring in await _storage.GetAllRecurringJobsAsync(cancellationToken))
                Report(recurring.JobTypeName);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logger?.Error($"Unregistered job scan failed: {ex.Message}", ex);
        }

        void Report(string storedJobName)
        {
            if (seen.Add(storedJobName) && !registry.TryGet(storedJobName, out _))
                _logger?.Error(JobRegistry.UnregisteredMessage(storedJobName));
        }
    }

    private JobRegistry ReadRegistry()
    {
        using var scope = _scopeFactory.CreateScope();
        return scope.Resolver.GetService<JobRegistry>() ?? new JobRegistry();
    }

    /// <inheritdoc />
    public Task StopAsync()
    {
        lock (_stateGate)
        {
            if (_stopTask is not null)
                return _stopTask;
            if (_cts is null)
                return Task.CompletedTask;
            return _stopTask = StopCoreAsync();
        }
    }

    private async Task StopCoreAsync()
    {
        // Returning to the caller before any work lets StopAsync store this task before the stop can clear it.
        await Task.Yield();

        try
        {
            await StopLoopsAsync();
        }
        catch
        {
            // The reference is dropped below: abandon the old workers' claims while it can still be reached.
            _abandonCts?.Cancel();
            throw;
        }
        finally
        {
            lock (_stateGate)
            {
                _cts = null;
                _abandonCts = null;
                _workers = null;
                _scheduledPoller = null;
                _recurringScheduler = null;
                _maintenanceTask = null;
                _scanTask = null;
                _stopTask = null;
                _starting = false;
            }
        }

        _logger?.Information("Job server stopped");
    }

    private async Task StopLoopsAsync()
    {
        // Cancelled before anything that can throw, so a failed stop leaves no loop running unreferenced.
        _cts?.Cancel();

        _logger?.Information("Job server stopping...");

        var pending = new List<Task>();
        if (_workers is not null)
            pending.AddRange(_workers.Select(worker => worker.WaitAsync()));
        if (_scheduledPoller is not null)
            pending.Add(_scheduledPoller.WaitAsync());
        if (_recurringScheduler is not null)
            pending.Add(_recurringScheduler.WaitAsync());
        if (_maintenanceTask is not null)
            pending.Add(_maintenanceTask.WaitAsync());
        if (_scanTask is not null)
            pending.Add(_scanTask);

        var all = Task.WhenAll(pending);
        var timeout = _options.ShutdownTimeout;
        var ended = true;
        if (timeout == Timeout.InfiniteTimeSpan)
        {
            await all;
        }
        else
        {
            using var delayCts = new CancellationTokenSource();
            await Task.WhenAny(all, Task.Delay(timeout, _timeProvider, delayCts.Token));
            delayCts.Cancel();
            if (all.IsCompleted)
                await all;
            else
                ended = false;
        }

        if (ended)
        {
            _cts?.Dispose();
            _abandonCts?.Dispose();
        }
        else
        {
            // Neither source is disposed: an abandoned worker still holds both tokens.
            var seconds = timeout.TotalSeconds.ToString(CultureInfo.InvariantCulture);
            foreach (var worker in _workers ?? [])
            {
                if (worker.CurrentJobId is { } jobId)
                {
                    _logger?.Warning(
                        $"Job {jobId} was still running when the shutdown timeout of {seconds}s passed; "
                            + "it stays Processing until the abandoned-job sweep re-enqueues it."
                    );
                }
            }
            _abandonCts?.Cancel();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        lock (_stateGate)
            _disposed = true;

        await StopAsync();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_stateGate)
            _disposed = true;

        try
        {
            // Run the stop on the thread pool rather than blocking the caller's context:
            // a UI thread waiting on a continuation scheduled back onto itself deadlocks.
            // Prefer DisposeAsync where the caller can await it.
            Task.Run(StopAsync).GetAwaiter().GetResult();
        }
        catch
        {
            // Best-effort: cancel immediately if graceful stop fails
            _cts?.Cancel();
            _cts?.Dispose();
        }
    }
}
