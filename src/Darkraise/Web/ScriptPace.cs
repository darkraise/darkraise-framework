using System.Globalization;

namespace Darkraise.Web;

// How much of the time the page's scripts take (D10), measured over the last ten seconds: past half of it their timers are
// held back, past four fifths or after three tasks ended by the deadline they are stopped.
internal sealed class ScriptPace
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HeldAbove = Window / 2;
    private static readonly TimeSpan StoppedFrom = Window * 0.8;
    private const int MaxTimeouts = 3;

    // Tasks that end this close together are kept as one.
    private static readonly TimeSpan Grain = TimeSpan.FromMilliseconds(50);

    private readonly LinkedList<(TimeSpan End, TimeSpan Length)> _tasks = new();
    private readonly Queue<TimeSpan> _timeouts = new();

    public void Add(TimeSpan end, TimeSpan length, bool timedOut)
    {
        Drop(end);
        if (_tasks.Last is { } last && end - last.Value.End < Grain)
            last.Value = (last.Value.End, last.Value.Length + length);
        else
            _tasks.AddLast((end, length));
        if (timedOut)
            _timeouts.Enqueue(end);
    }

    public TimeSpan Used(TimeSpan now)
    {
        Drop(now);
        TimeSpan used = TimeSpan.Zero;
        foreach ((TimeSpan end, TimeSpan length) in _tasks)
            used += length < end - now + Window ? length : end - now + Window;
        return used;
    }

    public bool IsHeld(TimeSpan now) => Used(now) > HeldAbove;

    // Why the scripts are to be stopped, or null.
    public string? Excess(TimeSpan now)
    {
        if (Used(now) is var used && used >= StoppedFrom)
            return string.Create(
                CultureInfo.InvariantCulture,
                $"The scripts ran for {used.TotalSeconds:0.0} of the last {Window.TotalSeconds:0} seconds: they were stopped."
            );
        return _timeouts.Count >= MaxTimeouts
            ? $"The scripts ran past their time {_timeouts.Count} times in {Window.TotalSeconds:0} seconds: they were stopped."
            : null;
    }

    private void Drop(TimeSpan now)
    {
        while (_tasks.First is { } first && first.Value.End <= now - Window)
            _tasks.RemoveFirst();
        while (_timeouts.TryPeek(out TimeSpan at) && at <= now - Window)
            _timeouts.Dequeue();
    }
}
