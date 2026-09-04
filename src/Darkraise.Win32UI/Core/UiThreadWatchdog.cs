namespace Darkraise.Win32UI.Core;

/// <summary>
/// One observation of the UI thread failing to return to the message pump.
/// <see cref="Recovered"/> is false for the report raised when <see cref="UiThreadWatchdog.Start"/>'s
/// threshold is first crossed and true for the follow-up raised once the pump starts moving again,
/// which is the one that carries the stall's full magnitude.
/// </summary>
/// <param name="Duration">How long the pump had been blocked when this was observed. Rounded up to the
/// watchdog's poll interval, so treat it as a lower bound with that granularity.</param>
/// <param name="Activity">The innermost <see cref="UiThreadWatchdog.Activity"/> label in scope on the UI
/// thread, or null when the blocking code never declared one.</param>
/// <param name="Message">The Win32 message being dispatched when the thread stopped returning.</param>
/// <param name="Recovered">False for the report raised when the threshold is crossed, true for the one
/// raised once the pump moves again.</param>
public readonly record struct UiThreadStall(TimeSpan Duration, string? Activity, uint Message, bool Recovered);

/// <summary>
/// Watches the message pump from a background thread and reports when the UI thread stops returning to
/// it for longer than a threshold — the "app is frozen" symptom that synchronous file, network, or hash
/// work in an event handler produces.
///
/// <para>This is a diagnostic, not a cure: nothing here can move blocking work off the UI thread. What it
/// buys is that the next such regression names itself in the log instead of arriving as a bug report. Pair
/// it with <see cref="Controls.AsyncContent"/>, which is the fix side of the same problem.</para>
///
/// <para><b>Cost when stopped</b> is two predictable branches per dispatched message; the watchdog thread
/// does not exist until <see cref="Start"/>. Leave it on in development builds and gate it behind a switch
/// in shipping ones.</para>
///
/// <para><b>Modal loops produce false positives.</b> Win32 runs its own nested pump inside
/// <c>DispatchMessage</c> for menus, native dialogs, and the window move/size loop, so from
/// <see cref="MessageLoop"/>'s vantage point one dispatch lasts as long as the user holds the title bar.
/// Bracket such regions with <see cref="Pause"/>/<see cref="Resume"/> if they turn out to be noisy.</para>
/// </summary>
public static class UiThreadWatchdog
{
    private static volatile bool _enabled;
    private static long _dispatchStartedTicks; // 0 = the pump is idle, not inside a dispatch
    private static long _activityStartedTicks; // 0 = no labelled activity is open
    private static int _currentMessage;
    private static int _pauseDepth;
    private static string? _activity;

    private static Thread? _thread;
    private static CancellationTokenSource? _cts;
    private static Action<UiThreadStall>? _onStall;
    private static TimeSpan _threshold;
    private static TimeSpan _poll;

    /// <summary>Whether the watchdog is currently running.</summary>
    public static bool IsRunning => _enabled;

    /// <summary>
    /// Begin watching. <paramref name="onStall"/> is raised ON THE WATCHDOG THREAD — by definition the UI
    /// thread is wedged and cannot run it — so the handler must be thread-safe and must not touch controls.
    /// Writing to a log file is the intended use. A second call restarts with the new settings.
    /// </summary>
    /// <param name="onStall">Receives each stall report. Raised on the watchdog thread.</param>
    /// <param name="threshold">How long the pump may be blocked before it counts as a stall. Below roughly
    /// four times <paramref name="pollInterval"/> the reported durations get coarse.</param>
    /// <param name="pollInterval">How often to sample. Defaults to a quarter of <paramref name="threshold"/>,
    /// clamped to [10ms, 250ms].</param>
    public static void Start(TimeSpan threshold, Action<UiThreadStall> onStall, TimeSpan? pollInterval = null)
    {
        ArgumentNullException.ThrowIfNull(onStall);
        if (threshold <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(threshold), "Stall threshold must be positive.");

        Stop();

        _threshold = threshold;
        _poll = pollInterval ?? TimeSpan.FromMilliseconds(Math.Clamp(threshold.TotalMilliseconds / 4, 10, 250));
        _onStall = onStall;
        _cts = new CancellationTokenSource();
        _enabled = true;

        var token = _cts.Token;
        _thread = new Thread(() => Watch(token))
        {
            IsBackground = true, // must never hold up process exit
            Name = "UiThreadWatchdog",
            Priority = ThreadPriority.BelowNormal,
        };
        _thread.Start();
    }

    /// <summary>Stop watching and release the watchdog thread. Safe to call when never started.</summary>
    public static void Stop()
    {
        _enabled = false;
        var cts = _cts;
        _cts = null;
        cts?.Cancel();

        var thread = _thread;
        _thread = null;
        // Bounded: the loop only ever waits on the cancellable handle, so this returns promptly. The join
        // exists so a test can Start again without racing the previous run's final callback.
        thread?.Join(TimeSpan.FromSeconds(1));

        cts?.Dispose();
        _onStall = null;
        Volatile.Write(ref _dispatchStartedTicks, 0);
        Volatile.Write(ref _activityStartedTicks, 0);
        _activity = null;
        Volatile.Write(ref _pauseDepth, 0);
    }

    /// <summary>
    /// Label the work the UI thread is about to do, so a stall report can name it. Nests, and restores the
    /// enclosing label on dispose. Call only from the UI thread: one label is published at a time, and a
    /// background caller would overwrite whatever the UI thread had in scope.
    ///
    /// <para>An outermost scope is also timed in its own right, which is what gives the watchdog any reach
    /// outside the message pump — startup runs before <see cref="MessageLoop.Run"/> begins dispatching, so
    /// work there blocks the user without ever showing up as a slow dispatch. Keep scopes around discrete
    /// operations; one held open across many pump iterations would read as a permanent stall.</para>
    /// </summary>
    public static ActivityScope Activity(string label)
    {
        if (!_enabled)
            return default;

        var previous = _activity;
        _activity = label;
        bool outermost = previous is null;
        if (outermost)
            Volatile.Write(ref _activityStartedTicks, Math.Max(1, Environment.TickCount64));
        return new ActivityScope(previous, outermost);
    }

    /// <summary>
    /// Suppress stall reporting until the matching <see cref="Resume"/>. Nests. Use around a region that is
    /// legitimately allowed to block the pump — a nested modal loop, or a startup phase that loads
    /// synchronously by design.
    /// </summary>
    public static void Pause() => Interlocked.Increment(ref _pauseDepth);

    /// <summary>Undo one <see cref="Pause"/>.</summary>
    public static void Resume()
    {
        if (Interlocked.Decrement(ref _pauseDepth) < 0)
            Interlocked.Exchange(ref _pauseDepth, 0);
    }

    /// <summary>Called by <see cref="MessageLoop"/> as it hands a message to the window procedure.</summary>
    internal static void BeginDispatch(uint message)
    {
        if (!_enabled)
            return;
        Volatile.Write(ref _currentMessage, (int)message);
        // Ticks are milliseconds since boot, so only a message dispatched in the first millisecond of
        // uptime could collide with the idle sentinel; floor at 1 rather than reason about that.
        Volatile.Write(ref _dispatchStartedTicks, Math.Max(1, Environment.TickCount64));
    }

    /// <summary>Called by <see cref="MessageLoop"/> once the window procedure returns.</summary>
    internal static void EndDispatch()
    {
        if (!_enabled)
            return;
        Volatile.Write(ref _dispatchStartedTicks, 0);
    }

    private static void Watch(CancellationToken token)
    {
        long reportedStart = 0;
        long lastObserved = 0;

        while (!token.IsCancellationRequested)
        {
            if (token.WaitHandle.WaitOne(_poll))
                break;

            // A dispatch in flight is the primary signal; an open activity covers the phases where the pump
            // is not dispatching at all, startup above all.
            long start = Volatile.Read(ref _dispatchStartedTicks);
            if (start == 0)
                start = Volatile.Read(ref _activityStartedTicks);

            // The dispatch we reported has ended (or been replaced by a different one): close it out with
            // the largest elapsed we actually saw, which is the best magnitude available without making the
            // UI thread pay for a timestamp on every message it completes.
            if (reportedStart != 0 && start != reportedStart)
            {
                Raise(
                    new UiThreadStall(
                        TimeSpan.FromMilliseconds(lastObserved),
                        _activity,
                        (uint)Volatile.Read(ref _currentMessage),
                        Recovered: true
                    )
                );
                reportedStart = 0;
                lastObserved = 0;
            }

            if (start == 0)
                continue;

            long elapsed = Environment.TickCount64 - start;
            if (elapsed < _threshold.TotalMilliseconds || Volatile.Read(ref _pauseDepth) > 0)
                continue;

            lastObserved = elapsed;
            if (reportedStart == start)
                continue; // already reported this one; the recovery report carries the final duration

            reportedStart = start;
            Raise(
                new UiThreadStall(
                    TimeSpan.FromMilliseconds(elapsed),
                    _activity,
                    (uint)Volatile.Read(ref _currentMessage),
                    Recovered: false
                )
            );
        }
    }

    private static void Raise(UiThreadStall stall)
    {
        try
        {
            _onStall?.Invoke(stall);
        }
        catch
        {
            // A throwing diagnostic handler must not take down the watchdog thread — and there is nowhere
            // to report the failure to, since reporting is the thing that just failed.
        }
    }

    /// <summary>Restores the enclosing <see cref="Activity"/> label. See <see cref="UiThreadWatchdog.Activity"/>.</summary>
    public readonly struct ActivityScope : IDisposable
    {
        private readonly string? _previous;
        private readonly bool _entered;
        private readonly bool _outermost;

        internal ActivityScope(string? previous, bool outermost)
        {
            _previous = previous;
            _entered = true;
            _outermost = outermost;
        }

        public void Dispose()
        {
            if (!_entered)
                return;
            _activity = _previous;
            if (_outermost)
                Volatile.Write(ref _activityStartedTicks, 0);
        }
    }

    /// <summary>Test seam: the label a stall report would currently carry.</summary>
    internal static string? CurrentActivityForTest => _activity;
}
