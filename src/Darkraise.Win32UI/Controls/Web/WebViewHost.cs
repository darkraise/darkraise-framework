using System.Diagnostics;
using Darkraise.Web;

namespace Darkraise.Win32UI.Controls.Web;

// The page's host in a window (plan D5): posts go through the UI thread's synchronization context and are followed by
// the control's pump, background work runs on the thread pool, and the clock is a monotonic stopwatch.
internal sealed class WebViewHost : IWebHost
{
    private readonly SynchronizationContext _context;
    private readonly Action _afterPost;
    private readonly long _start = Stopwatch.GetTimestamp();

    internal WebViewHost(Action afterPost)
    {
        _context =
            SynchronizationContext.Current
            ?? throw new InvalidOperationException("A WebView loads pages on a thread that runs a message loop.");
        _afterPost = afterPost;
    }

    public TimeSpan Now => Stopwatch.GetElapsedTime(_start);

    public void Post(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _context.Post(
            static state =>
            {
                var (callback, after) = ((Action, Action))state!;
                callback();
                after();
            },
            (callback, _afterPost)
        );
    }

    public void RunBackground(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        ThreadPool.QueueUserWorkItem(static work => work(), work, preferLocal: false);
    }
}
