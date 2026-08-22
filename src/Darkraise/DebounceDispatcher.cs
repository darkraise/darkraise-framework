using System;
using System.Threading;
using System.Threading.Tasks;

namespace Darkraise;

public class DebounceDispatcher<T>
{
    private Task<T>? _waitingTask;

    private Func<Task<T>>? _functToInvoke;

    private readonly object _locker = new object();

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
                    try
                    {
                        do
                        {
                            DateTime lastInvokeTime;
                            lock (_locker)
                            {
                                lastInvokeTime = _lastInvokeTime;
                            }

                            double remaining = _interval - (DateTime.UtcNow - lastInvokeTime).TotalMilliseconds;
                            await Task.Delay((int)(remaining < 0.0 ? 0.0 : remaining), cancellationToken);
                        } while (DelayCondition());

                        Func<Task<T>> funcToCall;
                        lock (_locker)
                        {
                            funcToCall = _functToInvoke!;
                        }

                        return await funcToCall();
                    }
                    finally
                    {
                        // Must run even when the wait is cancelled mid-delay, otherwise the
                        // completed task stays in _waitingTask forever and poisons every
                        // future debounce.
                        lock (_locker)
                        {
                            _waitingTask = null;
                        }
                    }
                },
                // Deliberately not the caller's token: a pre-cancelled token would make
                // Task.Run skip the delegate entirely, so the finally below would never
                // clear _waitingTask and every later debounce would return the dead task.
                // Cancellation is observed by the Task.Delay inside instead.
                CancellationToken.None
            );
            return _waitingTask;
        }
    }

    private bool DelayCondition()
    {
        lock (_locker)
        {
            return (DateTime.UtcNow - _lastInvokeTime).TotalMilliseconds < _interval;
        }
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
        DebounceAsync((Func<Task<bool>>)function, cancellationToken)
            .ContinueWith(
                t => System.Diagnostics.Debug.WriteLine($"Debounce action failed: {t.Exception?.GetBaseException()}"),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default
            );
    }
}
