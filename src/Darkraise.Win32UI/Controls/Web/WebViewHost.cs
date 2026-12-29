using System.Diagnostics;
using Darkraise.Web;
using Darkraise.Win32UI.Automation.Dialog;

namespace Darkraise.Win32UI.Controls.Web;

// The page's host in a window (plan D5): posts go through the UI thread's synchronization context and are followed by
// the control's pump, background work runs on the thread pool, and the clock is a monotonic stopwatch.
internal sealed class WebViewHost : IWebHost
{
    private readonly SynchronizationContext _context;
    private readonly Action _afterPost;
    private readonly Func<string, bool> _setClipboard;
    private readonly Func<IntPtr> _owner;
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

    // The page's own words, so the caption says whose they are.
    public void ShowAlert(string message) => AutomationDialog.ShowOver(_owner(), message, "Message from the page");

    // Test seams: where the user puts a file (null: nowhere), given the name the page suggests; and how the user is told
    // that it could not be written.
    internal Func<string, string?>? AskWhere { get; set; }

    internal Action<string>? TellFailure { get; set; }

    public bool SaveFile(WebFileDownload file)
    {
        ArgumentNullException.ThrowIfNull(file);
        string? path = AskWhere is { } ask
            ? ask(file.SuggestedName)
            : AutomationDialog.ShowSaveFileOver(
                _owner(),
                "Save a file from the page",
                "All files (*.*)|*.*",
                null,
                file.SuggestedName
            );
        if (path is null)
            return true;
        RunBackground(() =>
        {
            if (FileReplacement.Write(path, file.Content) is not { } reason)
                return;
            string message = $"{path}\n\nThe file could not be saved: {reason}";
            Post(() =>
            {
                if (TellFailure is { } tell)
                    tell(message);
                else
                    AutomationDialog.ShowOver(_owner(), message, "Save a file from the page");
            });
        });
        return true;
    }
}
