using System.Diagnostics;
using Darkraise.Web;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Controls.Web;

// The page's host in a window (plan D5): posts go through the UI thread's synchronization context and are followed by
// the control's pump, background work runs on the thread pool, and the clock is a monotonic stopwatch.
internal sealed class WebViewHost : IWebHost
{
    private const int MaxAlertsWaiting = 4;

    private readonly SynchronizationContext _context;
    private readonly Action _afterPost;
    private readonly Func<string, bool> _setClipboard;
    private readonly Func<IntPtr> _owner;
    private int _alertsWaiting;
    private readonly long _start = Stopwatch.GetTimestamp();

    internal WebViewHost(Action afterPost, Func<string, bool> setClipboard, Func<IntPtr> owner)
    {
        _context =
            SynchronizationContext.Current
            ?? throw new InvalidOperationException("A WebView loads pages on a thread that runs a message loop.");
        _afterPost = afterPost;
        _setClipboard = setClipboard;
        _owner = owner;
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

    public bool SetClipboardText(string text) => _setClipboard(text);

    // Shown once the script's task has ended: a message box runs a message loop, which must not reach the page while its
    // script is running. A script that alerts without end shows a few and no more.
    public void ShowAlert(string message)
    {
        if (_alertsWaiting >= MaxAlertsWaiting)
            return;
        _alertsWaiting++;
        Post(() =>
        {
            try
            {
                NativeMethods.MessageBoxW(_owner(), message, null, 0);
            }
            finally
            {
                _alertsWaiting--;
            }
        });
    }
}
