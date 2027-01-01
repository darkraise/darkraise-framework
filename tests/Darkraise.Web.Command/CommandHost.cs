using System.Diagnostics;
using Darkraise.Layout.Painting;

namespace Darkraise.Web.Command;

// Runs a page on the calling thread. The clock is the machine's plus the time skipped, so that the page's own limits hold
// and a wait takes no longer than the page's work.
internal sealed class CommandHost(DateTimeOffset start) : IWebHost
{
    private const int MaxRounds = 100;
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(16);

    // The machine's time a page's timers may take, whatever wait was asked for.
    private static readonly TimeSpan MaxWork = TimeSpan.FromSeconds(60);

    private readonly Queue<Action> _queue = new();
    private readonly long _start = Stopwatch.GetTimestamp();
    private TimeSpan _skipped;

    // What the page showed last.
    internal DisplayList? Shown { get; private set; }

    // The time of day, which goes on with the page's clock.
    internal DateTimeOffset WallClock => start + Now;

    public TimeSpan Now => Stopwatch.GetElapsedTime(_start) + _skipped;

    public void Post(Action callback) => _queue.Enqueue(callback);

    public void RunBackground(Action work) => _queue.Enqueue(work);

    public bool SetClipboardText(string text) => false;

    public void ShowAlert(string message) { }

    internal void RunQueue()
    {
        while (_queue.TryDequeue(out Action? next))
            next();
    }

    // Lays the page out and reads the images it asks for until it asks for no more.
    internal void Settle(WebPage page)
    {
        for (int round = 0; round < MaxRounds; round++)
        {
            RunQueue();
            DisplayList? frame = page.Update();
            Shown = frame ?? Shown;
            if (frame is null && _queue.Count == 0)
                return;
        }
    }

    // Gives the page a time for its timers and frames; false when their work was cut. What the page computes meanwhile is not
    // part of it, or a slow machine would show less of the page.
    internal bool Wait(WebPage page, TimeSpan time)
    {
        TimeSpan end = _skipped + time;
        long start = Stopwatch.GetTimestamp();
        while (page.NextWake is { } next)
        {
            if (Stopwatch.GetElapsedTime(start) > MaxWork)
                return false;
            TimeSpan ahead = next - Now;
            // A page that asks for a frame now, and for the next one after it, gets them at a screen's pace.
            if (ahead <= TimeSpan.Zero)
                ahead = Frame;
            if (ahead >= end - _skipped)
                break;
            _skipped += ahead;
            Settle(page);
        }
        _skipped = end;
        Settle(page);
        return true;
    }
}
