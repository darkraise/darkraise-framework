using System.Collections.Concurrent;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// The one thread a <see cref="ViewportFramePump"/> measures shown frames on (spec §6.1), so a measurement holds neither
/// the render lane nor the UI thread. Work runs in the order it was posted, one item at a time.
/// </summary>
internal sealed class FrameAnalysisWorker : IDisposable
{
    public const string ThreadName = "Darkraise frame analysis";

    /// <summary>
    /// Long enough for a measurement already running to finish (a 2-megapixel frame takes a few milliseconds); a run
    /// that never returns is left to its background thread rather than hanging the UI thread that disposes.
    /// </summary>
    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(2);

    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;
    private int _disposed;

    public FrameAnalysisWorker()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = ThreadName };
        _thread.Start();
    }

    internal bool IsRunningForTest => _thread.IsAlive;

    public void Post(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        _work.Add(work);
    }

    private void Run()
    {
        foreach (var work in _work.GetConsumingEnumerable())
            work();
    }

    /// <summary>
    /// Lets the work already posted finish, then joins the thread, except when called from the worker's own thread.
    /// </summary>
    public void Dispose()
    {
        // Not _work.IsAddingCompleted: it throws once the collection below has been disposed.
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _work.CompleteAdding();
        // A run that disposes its own worker would wait the whole timeout for itself; its loop ends once that run
        // returns, and the collection is left undisposed, as after a join that times out.
        if (Thread.CurrentThread == _thread)
            return;
        // A thread still inside a run keeps enumerating the collection, so it is disposed only once the thread is gone.
        if (_thread.Join(JoinTimeout))
            _work.Dispose();
    }
}
