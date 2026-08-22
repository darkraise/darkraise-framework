using Darkraise.Logging;

namespace Darkraise.WpfEx;

/// <summary>
/// Manages a named mutex for single-instance application enforcement.
/// </summary>
internal sealed class ResourceMutex : IDisposable
{
    private static readonly ISimpleLogger Logger = new SimpleLogger(nameof(ResourceMutex)).AddSink(
        new SimpleDebugSink(LogLevel.Warning)
    );
    private readonly string _mutexId;
    private readonly string _resourceName;
    private Mutex? _applicationMutex;

    private ResourceMutex(string mutexId, string? resourceName = null)
    {
        _mutexId = mutexId;
        _resourceName = resourceName ?? mutexId;
    }

    /// <summary>
    /// Gets whether the mutex is currently locked (owned by this instance).
    /// </summary>
    public bool IsLocked { get; private set; }

    /// <summary>
    /// Creates a new ResourceMutex and attempts to acquire the lock.
    /// </summary>
    /// <param name="mutexId">The unique mutex identifier.</param>
    /// <param name="resourceName">The friendly resource name for logging.</param>
    /// <param name="global">Whether to use a global (cross-user) mutex.</param>
    /// <returns>The ResourceMutex instance.</returns>
    public static ResourceMutex Create(string mutexId, string? resourceName = null, bool global = false)
    {
        if (string.IsNullOrEmpty(mutexId))
        {
            mutexId = Guid.NewGuid().ToString();
        }
        var applicationMutex = new ResourceMutex((global ? @"Global\" : @"Local\") + mutexId, resourceName);
        applicationMutex.Lock();
        return applicationMutex;
    }

    /// <summary>
    /// Attempts to acquire the mutex lock.
    /// </summary>
    /// <returns>True if the lock was acquired, false otherwise.</returns>
    public bool Lock()
    {
        IsLocked = true;
        try
        {
            _applicationMutex = new Mutex(true, _mutexId, out var createdNew);

            if (!createdNew)
            {
                // Zero timeout: another instance either holds the mutex right now or it does
                // not. Waiting two seconds only delays telling the user, since a running
                // instance is not going to release it.
                IsLocked = _applicationMutex.WaitOne(TimeSpan.Zero, false);
                if (!IsLocked)
                {
                    _applicationMutex.Dispose();
                    _applicationMutex = null;
                }
            }
        }
        catch (AbandonedMutexException)
        {
            Logger.Warning($"{_resourceName} didn't cleanup correctly, but we got the mutex {_mutexId}.");
        }
        catch (UnauthorizedAccessException)
        {
            Logger.Error(
                $"{_resourceName} is most likely already running for a different user in the same session, can't create/get mutex {_mutexId} due to error."
            );
            IsLocked = false;
        }
        catch (Exception ex)
        {
            Logger.Error($"Problem obtaining the Mutex {_mutexId} for {_resourceName}, assuming it was already taken!", ex);
            IsLocked = false;
        }

        return IsLocked;
    }

    private bool _disposedValue;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposedValue)
        {
            return;
        }
        _disposedValue = true;
        if (_applicationMutex is null)
        {
            return;
        }
        try
        {
            if (IsLocked)
            {
                _applicationMutex.ReleaseMutex();
                IsLocked = false;
            }
            _applicationMutex.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Error($"Error releasing Mutex {_mutexId} for {_resourceName}", ex);
        }
        _applicationMutex = null;
    }
}
