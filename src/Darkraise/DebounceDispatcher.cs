using System;
using System.Threading;
using System.Threading.Tasks;

namespace Darkraise;

public class DebounceDispatcher<T>
{
    private Task<T>? _waitingTask;

    private Func<Task<T>>? _functToInvoke;

    private object _locker = new object();

    private DateTime _lastInvokeTime;

    private readonly int _interval;

    public DebounceDispatcher(int interval)
    {
        _interval = interval;
    }

    public Task<T> DebounceAsync(Func<Task<T>> function, CancellationToken cancellationToken = default)
    {
        lock (_locker)
        {
            _functToInvoke = function;
            _lastInvokeTime = DateTime.UtcNow;
            if (_waitingTask != null)
            {
                return _waitingTask;
            }

            _waitingTask = Task.Run(
                async delegate
                {
                    do
                    {
                        double num = _interval - (DateTime.UtcNow - _lastInvokeTime).TotalMilliseconds;
                        await Task.Delay((int)((num < 0.0) ? 0.0 : num), cancellationToken);
                    } while (DelayContidion());
                    try
                    {
                        return await _functToInvoke();
                    }
                    catch (Exception)
                    {
                        throw;
                    }
                    finally
                    {
                        lock (_locker)
                        {
                            _waitingTask = null;
                        }
                    }
                },
                cancellationToken
            );
            return _waitingTask;
        }
    }

    private bool DelayContidion()
    {
        return (DateTime.UtcNow - _lastInvokeTime).TotalMilliseconds < _interval;
    }
}

public class DebounceDispatcher(int interval) : DebounceDispatcher<bool>(interval)
{
    public Task DebounceAsync(Func<Task> function, CancellationToken cancellationToken = default(CancellationToken))
    {
        return DebounceAsync(
            async delegate
            {
                await function();
                return true;
            },
            cancellationToken
        );
    }

    public void Debounce(Action action, CancellationToken cancellationToken = default(CancellationToken))
    {
        Task<bool> function() =>
            Task.Run(
                delegate
                {
                    action();
                    return true;
                },
                cancellationToken
            );
        DebounceAsync((Func<Task<bool>>)function, cancellationToken);
    }
}
