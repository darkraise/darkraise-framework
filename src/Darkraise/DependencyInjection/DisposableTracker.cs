namespace Darkraise.DependencyInjection;

/// <summary>
/// Tracks container-owned instances and disposes them in REVERSE creation order, so a service
/// is disposed before the dependencies it was constructed from.
/// </summary>
internal sealed class DisposableTracker
{
    private readonly List<object> _tracked = [];
    private readonly object _lock = new();
    private bool _closed;

    /// <summary>
    /// Tracks a disposable instance. Returns false once the tracker has been drained: the owner is disposed, and the
    /// instance would never be disposed.
    /// </summary>
    public bool TryTrack(object instance)
    {
        lock (_lock)
        {
            if (_closed)
                return false;
            if (instance is not (IDisposable or IAsyncDisposable))
                return true;

            // The same instance can be registered under several service types; tracking it
            // twice would dispose it twice.
            foreach (var existing in _tracked)
            {
                if (ReferenceEquals(existing, instance))
                    return true;
            }

            _tracked.Add(instance);
            return true;
        }
    }

    private object[] Drain()
    {
        lock (_lock)
        {
            _closed = true;
            var snapshot = _tracked.ToArray();
            _tracked.Clear();
            return snapshot;
        }
    }

    public void DisposeAll(Action<Exception>? onError)
    {
        var tracked = Drain();

        for (var i = tracked.Length - 1; i >= 0; i--)
        {
            try
            {
                switch (tracked[i])
                {
                    case IDisposable disposable:
                        disposable.Dispose();
                        break;
                    case IAsyncDisposable asyncDisposable:
                        asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
                        break;
                }
            }
            catch (Exception ex)
            {
                onError?.Invoke(ex);
            }
        }
    }

    public async ValueTask DisposeAllAsync(Action<Exception>? onError)
    {
        var tracked = Drain();

        for (var i = tracked.Length - 1; i >= 0; i--)
        {
            try
            {
                switch (tracked[i])
                {
                    case IAsyncDisposable asyncDisposable:
                        await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                        break;
                    case IDisposable disposable:
                        disposable.Dispose();
                        break;
                }
            }
            catch (Exception ex)
            {
                onError?.Invoke(ex);
            }
        }
    }
}
