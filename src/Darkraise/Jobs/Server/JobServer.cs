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

    private CancellationTokenSource? _cts;
    private JobWorker[]? _workers;
    private ScheduledJobPoller? _scheduledPoller;
    private RecurringJobScheduler? _recurringScheduler;
    private MaintenanceTask? _maintenanceTask;
    private Task? _scanTask;
    private bool _disposed;
    private int _starting;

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
        : this(storage, scopeFactory, options, logger, cancellationSignal)
    {
        _registry = registry;
    }

    /// <inheritdoc />
    public bool IsRunning => _cts is not null && !_cts.IsCancellationRequested;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (Interlocked.CompareExchange(ref _starting, 1, 0) != 0)
            return Task.CompletedTask;

        if (IsRunning)
            throw new InvalidOperationException("Job server is already running.");

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _cts.Token;

        var registry = _registry ?? ReadRegistry();
        var executor = new JobExecutor(_scopeFactory, _storage, _options, _logger, registry, _cancellationSignal);

        // Start workers
        _workers = new JobWorker[_options.WorkerCount];
        for (var i = 0; i < _options.WorkerCount; i++)
        {
            _workers[i] = new JobWorker(i, _storage, executor, _options, _logger);
            _workers[i].Start(token);
        }

        _scanTask = Task.Run(() => ReportUnregisteredAsync(registry, token), CancellationToken.None);

        // Start scheduled job poller
        _scheduledPoller = new ScheduledJobPoller(_storage, _options, _logger);
        _scheduledPoller.Start(token);

        // Start recurring job scheduler
        _recurringScheduler = new RecurringJobScheduler(_storage, _options, _logger, registry);
        _recurringScheduler.Start(token);

        // Start maintenance
        _maintenanceTask = new MaintenanceTask(_storage, _options, _logger);
        _maintenanceTask.Start(token);

        _logger?.Information($"Job server started with {_options.WorkerCount} workers (server: {_options.ServerName})");

        return Task.CompletedTask;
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
    public async Task StopAsync()
    {
        if (!IsRunning)
            return;

        _logger?.Information("Job server stopping...");

        _cts?.Cancel();

        // Wait for all workers
        if (_workers is not null)
        {
            foreach (var worker in _workers)
            {
                await worker.WaitAsync();
            }
        }

        // Wait for background tasks
        if (_scheduledPoller is not null)
            await _scheduledPoller.WaitAsync();

        if (_recurringScheduler is not null)
            await _recurringScheduler.WaitAsync();

        if (_maintenanceTask is not null)
            await _maintenanceTask.WaitAsync();

        if (_scanTask is not null)
            await _scanTask;

        _cts?.Dispose();
        _cts = null;
        _workers = null;
        _scheduledPoller = null;
        _recurringScheduler = null;
        _maintenanceTask = null;
        _scanTask = null;
        Interlocked.Exchange(ref _starting, 0);

        _logger?.Information("Job server stopped");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        await StopAsync();
        _disposed = true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;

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

        _disposed = true;
    }
}
