namespace Darkraise.Jobs.Storage;

/// <summary>
/// Internal lock for file storage operations. Guards against concurrent access from other
/// threads via a semaphore and from other processes via an exclusively opened lock file,
/// so several job servers can share one storage directory without double-claiming jobs.
/// </summary>
internal sealed class StorageLock : IDisposable
{
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMilliseconds(100);

    private readonly SemaphoreSlim _semaphore;
    private FileStream? _fileLock;
    private bool _acquired;

    private StorageLock(SemaphoreSlim semaphore)
    {
        _semaphore = semaphore;
    }

    /// <summary>
    /// Acquires the lock, waiting indefinitely.
    /// </summary>
    /// <param name="semaphore">The in-process semaphore to acquire.</param>
    /// <param name="lockFilePath">Path of the file used as the cross-process mutex.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A StorageLock holding both the semaphore and the file lock.</returns>
    public static async Task<StorageLock> AcquireAsync(
        SemaphoreSlim semaphore,
        string lockFilePath,
        CancellationToken cancellationToken = default
    )
    {
        var lockInstance = new StorageLock(semaphore);
        await semaphore.WaitAsync(cancellationToken);
        lockInstance._acquired = true;

        try
        {
            lockInstance._fileLock = await AcquireFileLockAsync(lockFilePath, cancellationToken);
        }
        catch
        {
            lockInstance.Dispose();
            throw;
        }

        return lockInstance;
    }

    private static async Task<FileStream> AcquireFileLockAsync(string path, CancellationToken cancellationToken)
    {
        var delay = TimeSpan.FromMilliseconds(5);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None);
            }
            catch (IOException)
            {
                // Held by another process.
            }
            catch (UnauthorizedAccessException)
            {
                // Windows reports a share violation on a locked file this way in some cases.
            }

            await Task.Delay(delay, cancellationToken);
            delay = delay < MaxRetryDelay ? delay * 2 : MaxRetryDelay;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _fileLock?.Dispose();
        _fileLock = null;

        if (_acquired)
        {
            _semaphore.Release();
            _acquired = false;
        }
    }
}
