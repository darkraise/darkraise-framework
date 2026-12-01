using System.Diagnostics.CodeAnalysis;
using Darkraise.DependencyInjection;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Jobs.Server;

/// <summary>
/// Background job server that orchestrates workers, schedulers, and maintenance.
/// </summary>
public sealed class JobServer : IJobServer
{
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
    [RequiresUnreferencedCode(
        "Starts workers that resolve job types from stored names and deserialize arguments via reflection; the job and argument types must be preserved for trimming."
    )]
    [RequiresDynamicCode("Starts workers that deserialize job arguments to runtime types and invoke typed jobs via reflection.")]
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (Interlocked.CompareExchange(ref _starting, 1, 0) != 0)
            return Task.CompletedTask;

        if (IsRunning)
            throw new InvalidOperationException("Job server is already running.");

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _cts.Token;

        var executor = new JobExecutor(
            _scopeFactory,
            _storage,
            _options,
            _logger,
            _registry ?? ReadRegistry(),
            _cancellationSignal
        );

        // Start workers
        _workers = new JobWorker[_options.WorkerCount];
        for (var i = 0; i < _options.WorkerCount; i++)
        {
            _workers[i] = new JobWorker(i, _storage, executor, _options, _logger);
            _workers[i].Start(token);
        }

        // Start scheduled job poller
        _scheduledPoller = new ScheduledJobPoller(_storage, _options, _logger);
        _scheduledPoller.Start(token);

        // Start recurring job scheduler
        _recurringScheduler = new RecurringJobScheduler(_storage, _options, _logger);
        _recurringScheduler.Start(token);

        // Start maintenance
        _maintenanceTask = new MaintenanceTask(_storage, _options, _logger);
        _maintenanceTask.Start(token);

        _logger?.Information($"Job server started with {_options.WorkerCount} workers (server: {_options.ServerName})");

        return Task.CompletedTask;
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

        _cts?.Dispose();
        _cts = null;
        _workers = null;
        _scheduledPoller = null;
        _recurringScheduler = null;
        _maintenanceTask = null;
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
