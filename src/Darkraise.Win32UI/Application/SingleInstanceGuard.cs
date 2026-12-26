namespace Darkraise.Win32UI.Application;

/// <summary>
/// Cross-process single-instance gate. Backed by a named semaphore rather than a mutex so
/// acquisition is not thread-reentrant (a second acquire in the same process fails as it
/// should) and release is not thread-affine.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Semaphore _semaphore;
    private bool _disposed;

    private SingleInstanceGuard(Semaphore semaphore) => _semaphore = semaphore;

    /// <summary>
    /// Attempts to claim the instance slot for <paramref name="name"/>.
    /// Returns null when another instance already holds it, one that runs as administrator included.
    /// </summary>
    public static SingleInstanceGuard? TryAcquire(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        Semaphore semaphore;
        try
        {
            semaphore = new Semaphore(1, 1, @"Local\" + name, out _);
        }
        catch (UnauthorizedAccessException)
        {
            // It exists, and its creator has more rights than this process.
            return null;
        }
        if (semaphore.WaitOne(TimeSpan.Zero))
            return new SingleInstanceGuard(semaphore);

        semaphore.Dispose();
        return null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _semaphore.Release();
        _semaphore.Dispose();
    }
}
