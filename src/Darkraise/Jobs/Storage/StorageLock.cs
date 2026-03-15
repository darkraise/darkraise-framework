namespace Darkraise.Jobs.Storage;

/// <summary>
/// Internal async lock for file storage operations.
/// </summary>
internal sealed class StorageLock : IDisposable
{
    private readonly SemaphoreSlim _semaphore;
    private bool _acquired;

    private StorageLock(SemaphoreSlim semaphore)
    {
        _semaphore = semaphore;
    }

    /// <summary>
    /// Tries to acquire the lock within the specified timeout.
    /// </summary>
    /// <param name="semaphore">The semaphore to acquire.</param>
    /// <param name="timeout">The timeout duration.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A StorageLock if acquired, or null if the timeout expired.</returns>
    public static async Task<StorageLock?> TryAcquireAsync(
        SemaphoreSlim semaphore,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var lockInstance = new StorageLock(semaphore);
        lockInstance._acquired = await semaphore.WaitAsync(timeout, cancellationToken);
        return lockInstance._acquired ? lockInstance : null;
    }

    /// <summary>
    /// Acquires the lock, waiting indefinitely.
    /// </summary>
    /// <param name="semaphore">The semaphore to acquire.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A StorageLock.</returns>
    public static async Task<StorageLock> AcquireAsync(
        SemaphoreSlim semaphore,
        CancellationToken cancellationToken = default)
    {
        var lockInstance = new StorageLock(semaphore);
        await semaphore.WaitAsync(cancellationToken);
        lockInstance._acquired = true;
        return lockInstance;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_acquired)
        {
            _semaphore.Release();
            _acquired = false;
        }
    }
}
