using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Jobs.Server;

/// <summary>
/// Background worker that fetches and processes jobs.
/// </summary>
internal sealed class JobWorker
{
    private readonly int _workerId;
    private readonly IJobStorage _storage;
    private readonly JobExecutor _executor;
    private readonly JobsOptions _options;
    private readonly ISimpleLogger? _logger;
    private Task? _workerTask;
    private volatile string? _currentJobId;

    public JobWorker(int workerId, IJobStorage storage, JobExecutor executor, JobsOptions options, ISimpleLogger? logger)
    {
        _workerId = workerId;
        _storage = storage;
        _executor = executor;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Gets whether this worker is running.
    /// </summary>
    public bool IsRunning => _workerTask is not null && !_workerTask.IsCompleted;

    /// <summary>
    /// Gets the identifier of the job this worker is executing, or null between jobs.
    /// </summary>
    internal string? CurrentJobId => _currentJobId;

    /// <summary>
    /// Starts the worker background loop.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token to stop the worker.</param>
    /// <param name="abandonToken">Cancelled when a stop gives up waiting: the running job's claim is no longer renewed.</param>
    public void Start(CancellationToken cancellationToken, CancellationToken abandonToken)
    {
        _workerTask = Task.Run(() => RunAsync(cancellationToken, abandonToken), CancellationToken.None);
    }

    /// <summary>
    /// Waits for the worker to complete.
    /// </summary>
    public async Task WaitAsync()
    {
        if (_workerTask is not null)
        {
            try
            {
                await _workerTask;
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown
            }
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken, CancellationToken abandonToken)
    {
        _logger?.Debug($"Worker {_workerId} started");

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var job = await _storage.FetchNextJobAsync(_options.ServerName, cancellationToken);
                if (job is not null)
                {
                    _currentJobId = job.Id;
                    try
                    {
                        // The job is claimed: a cancelled write here would skip ExecuteAsync, whose shutdown path re-enqueues it.
                        await _storage.AddHistoryEntryAsync(
                            job.Id,
                            new JobHistoryEntry
                            {
                                State = JobState.Processing,
                                Timestamp = DateTime.UtcNow,
                                ServerName = _options.ServerName,
                            },
                            CancellationToken.None
                        );

                        await _executor.ExecuteAsync(job, cancellationToken, abandonToken);
                    }
                    finally
                    {
                        _currentJobId = null;
                    }
                }
                else
                {
                    // No jobs available, wait before polling again
                    await Task.Delay(_options.PollingInterval, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger?.Error($"Worker {_workerId} error: {ex.Message}", ex);
                // Wait before retrying to avoid tight error loops
                await Task.Delay(_options.PollingInterval, cancellationToken);
            }
        }

        _logger?.Debug($"Worker {_workerId} stopped");
    }
}
