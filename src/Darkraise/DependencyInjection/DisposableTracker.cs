namespace Darkraise.DependencyInjection;

/// <summary>
/// Tracks container-owned instances and disposes them in REVERSE creation order, so a service
/// is disposed before the dependencies it was constructed from.
/// </summary>
internal sealed class DisposableTracker
{
    private readonly List<object> _tracked = [];
    private readonly object _lock = new();

    public void Track(object instance)
    {
        if (instance is not (IDisposable or IAsyncDisposable))
            return;

        lock (_lock)
        {
            // The same instance can be registered under several service types; tracking it
            // twice would dispose it twice.
            foreach (var existing in _tracked)
            {
                if (ReferenceEquals(existing, instance))
                    return;
            }

            _tracked.Add(instance);
        }
    }

    private object[] Drain()
    {
        lock (_lock)
        {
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
