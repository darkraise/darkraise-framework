using System.Collections.Concurrent;

namespace Darkraise.Jobs;

/// <summary>
/// Default <see cref="IJobCancellationSignal"/> backed by a concurrent map.
/// </summary>
public sealed class JobCancellationSignal : IJobCancellationSignal
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public void Register(string jobId, CancellationTokenSource cancellationTokenSource)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        ArgumentNullException.ThrowIfNull(cancellationTokenSource);

        _running[jobId] = cancellationTokenSource;
    }

    /// <inheritdoc />
    public void Unregister(string jobId)
    {
        ArgumentNullException.ThrowIfNull(jobId);

        _running.TryRemove(jobId, out _);
    }

    /// <inheritdoc />
    public void Unregister(string jobId, CancellationTokenSource cancellationTokenSource)
    {
        ArgumentNullException.ThrowIfNull(jobId);
        ArgumentNullException.ThrowIfNull(cancellationTokenSource);

        _running.TryRemove(new KeyValuePair<string, CancellationTokenSource>(jobId, cancellationTokenSource));
    }

    /// <inheritdoc />
    public bool TryCancel(string jobId)
    {
        ArgumentNullException.ThrowIfNull(jobId);

        if (!_running.TryGetValue(jobId, out var cts))
            return false;

        try
        {
            cts.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            // The execution finished and disposed its source between the lookup and the
            // cancel. The job is already over, so there is nothing left to cancel.
            return false;
        }
    }
}
