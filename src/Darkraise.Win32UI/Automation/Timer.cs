namespace Darkraise.Win32UI.Automation;

/// <summary>
/// Provides delayed and periodic timer actions using <see cref="System.Threading.Timer"/>.
/// Zero external dependencies.
/// </summary>
public sealed class Timer : IDisposable
{
    System.Threading.Timer? _timer;
    readonly Action _callback;
    int _intervalMs;
    bool _isRunning;
    bool _oneShot;
    bool _disposed;

    Timer(int intervalMs, Action callback, bool oneShot)
    {
        _callback = callback;
        _intervalMs = intervalMs;
        _oneShot = oneShot;
    }

    /// <summary>Creates and starts a one-shot timer that fires after <paramref name="ms"/> milliseconds.</summary>
    public static Timer After(int ms, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new Timer(ms, callback, oneShot: true);
        timer.Start();
        return timer;
    }

    /// <summary>Creates and starts a repeating timer that fires every <paramref name="ms"/> milliseconds.</summary>
    public static Timer Every(int ms, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var timer = new Timer(ms, callback, oneShot: false);
        timer.Start();
        return timer;
    }

    /// <summary>Gets whether the timer is currently running.</summary>
    public bool IsRunning => _isRunning;

    /// <summary>Gets the current interval in milliseconds.</summary>
    public int Interval => _intervalMs;

    /// <summary>Stops the timer.</summary>
    public void Stop()
    {
        _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        _isRunning = false;
    }

    /// <summary>Triggers the callback immediately (in addition to the scheduled firing).</summary>
    public void Now()
    {
        ThreadPool.QueueUserWorkItem(_ => InvokeCallback());
    }

    // An exception escaping a timer callback or a bare threadpool work item terminates the process.
    private void InvokeCallback()
    {
        try
        {
            _callback();
        }
        catch (Exception ex)
        {
            AutomationFaults.Report("Timer callback", ex);
        }
    }

    /// <summary>Restarts the timer with the current interval.</summary>
    public void Restart()
    {
        Stop();
        Start();
    }

    /// <summary>Restarts the timer with a new interval.</summary>
    public void Restart(int ms)
    {
        _intervalMs = ms;
        Stop();
        Start();
    }

    /// <summary>Releases all resources used by the timer.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _isRunning = false;
        _timer?.Dispose();
        _timer = null;
    }

    void Start()
    {
        if (_disposed)
            return;

        _isRunning = true;
        var period = _oneShot ? Timeout.Infinite : _intervalMs;
        _timer = new System.Threading.Timer(
            _ =>
            {
                if (_oneShot)
                    _isRunning = false;

                InvokeCallback();
            },
            null,
            _intervalMs,
            period
        );
    }
}
