namespace Darkraise.Browser.Model;

/// <summary>
/// Writes the files of the profile away from the window's thread. A store calls <see cref="Save(string, Func{byte[]})"/> there after
/// each change, with a function over a copy of its data that nothing changes any more; that function makes the bytes, and the file is
/// written, on a thread of the pool: one file at a time, <see cref="Delay"/> after the first change that is not written yet, and with
/// the newest data alone. At the end the window awaits <see cref="FlushAsync"/>.
/// </summary>
public sealed class ProfileWriter
{
    private readonly IProfileFolder _folder;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (Action Write, DateTimeOffset Due)> _waiting = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);
    private ITimer? _timer;
    private DateTimeOffset _timerDue;
    private Task _last = Task.CompletedTask;

    /// <summary>Creates the writer.</summary>
    /// <param name="folder">The profile.</param>
    /// <param name="clock">What the delay is counted by.</param>
    public ProfileWriter(IProfileFolder folder, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(clock);
        (_folder, _clock) = (folder, clock);
    }

    /// <summary>Gets how long changes are gathered before they are written: one second.</summary>
    public static TimeSpan Delay { get; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets who is told that a file could not be written, with its name and why, on a thread of the pool. The change is
    /// kept in memory and goes with the next one that is saved, or with <see cref="FlushAsync"/>.
    /// </summary>
    public Action<string, Exception>? Failed { get; set; }

    /// <summary>Has a file written soon.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="content">Makes what it holds, on a thread of the pool.</param>
    public void Save(string name, Func<byte[]> content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Save(name, () => _folder.Write(name, content()));
    }

    /// <summary>Has a file deleted at once, and forgets what was to be written to it.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>A task that ends when it is gone, or when <see cref="Failed"/> was told that it is not.</returns>
    public Task DeleteAsync(string name) => RunAsync(name, () => _folder.Delete(name));

    /// <summary>Writes now what waits to be written.</summary>
    /// <returns>A task that ends when all is written or has failed; it never fails itself.</returns>
    public Task FlushAsync()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            return _last = AfterAsync(_last, () => WriteWaiting(DateTimeOffset.MaxValue));
        }
    }

    // Writes those that are due; what waits longer has another timer.
    private void OnTimer()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            // The timer may be a little early.
            DateTimeOffset due = _timerDue > _clock.GetUtcNow() ? _timerDue : _clock.GetUtcNow();
            foreach ((_, DateTimeOffset later) in _waiting.Values)
                if (later > due)
                    StartTimer(later);
            _last = AfterAsync(_last, () => WriteWaiting(due));
        }
    }

    private void StartTimer(DateTimeOffset due)
    {
        if (_timer is not null && _timerDue <= due)
            return;
        _timer?.Dispose();
        _timerDue = due;
        TimeSpan delay = due - _clock.GetUtcNow();
        _timer = _clock.CreateTimer(
            _ => OnTimer(),
            null,
            delay > TimeSpan.Zero ? delay : TimeSpan.Zero,
            Timeout.InfiniteTimeSpan
        );
    }

    /// <summary>Gets whether the last that was done to a file has failed.</summary>
    internal bool HasFailed(string name)
    {
        lock (_gate)
            return _failed.Contains(name);
    }

    /// <summary>Has a file written soon by an act of the store's own, which runs again with the next write when it fails.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="write">Writes it, on a thread of the pool.</param>
    /// <param name="delay">How long it waits when it does not wait yet; <see cref="Delay"/> when null.</param>
    internal void Save(string name, Action write, TimeSpan? delay = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        lock (_gate)
        {
            DateTimeOffset now = _clock.GetUtcNow();
            DateTimeOffset due = now + (delay ?? Delay);
            // One that failed waits without a timer, for the next change.
            if (_waiting.TryGetValue(name, out (Action, DateTimeOffset Due) before) && before.Due > now && before.Due < due)
                due = before.Due;
            _waiting[name] = (write, due);
            StartTimer(due);
        }
    }

    /// <summary>Does something to a file at once, in place of what was to be written to it.</summary>
    internal Task RunAsync(string name, Action act)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        lock (_gate)
        {
            _waiting.Remove(name);
            return _last = AfterAsync(_last, () => Try(name, act));
        }
    }

    private static async Task AfterAsync(Task before, Action act)
    {
        await before.ConfigureAwait(false);
        await Task.Run(act).ConfigureAwait(false);
    }

    private void WriteWaiting(DateTimeOffset due)
    {
        KeyValuePair<string, (Action Write, DateTimeOffset Due)>[] waiting;
        lock (_gate)
        {
            waiting = [.. _waiting.Where(file => file.Value.Due <= due)];
            foreach ((string name, _) in waiting)
                _waiting.Remove(name);
        }
        foreach ((string name, (Action write, _)) in waiting)
            if (!Try(name, write))
                lock (_gate)
                    _waiting.TryAdd(name, (write, DateTimeOffset.MinValue));
    }

    private bool Try(string name, Action act)
    {
        try
        {
            act();
            lock (_gate)
                _failed.Remove(name);
            return true;
        }
        catch (Exception e)
        {
            lock (_gate)
                _failed.Add(name);
            // Whatever it was, the files after it are still to be written.
            try
            {
                Failed?.Invoke(name, e);
            }
            catch (Exception) { }
            return false;
        }
    }
}
