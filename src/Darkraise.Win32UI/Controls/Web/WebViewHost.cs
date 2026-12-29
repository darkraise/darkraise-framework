using System.Diagnostics;
using Darkraise.Web;
using Darkraise.Win32UI.Automation.Dialog;
using Darkraise.Win32UI.Dialogs;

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
    private const string Caption = "Message from the page";

    // The themed prompt grows with its question, whose length is the page's to choose: its buttons stay on the screen.
    private const int PromptLines = 12;
    private const int PromptCharacters = 600;

    public void ShowAlert(string message) => AutomationDialog.ShowOver(_owner(), message, Caption);

    public bool ShowConfirm(string message) => AutomationDialog.AskOver(_owner(), message, Caption);

    public string? ShowPrompt(string message, string defaultText) =>
        ThemedDialogs.Prompt(PromptQuestion(message), Caption, defaultText);

    internal static string PromptQuestion(string message)
    {
        int end = Math.Min(message.Length, PromptCharacters);
        int lines = 1;
        for (int i = 0; i < end; i++)
            if (message[i] is '\n' && ++lines > PromptLines)
                end = i;
        if (end == message.Length)
            return message;
        if (char.IsHighSurrogate(message[end - 1]))
            end--;
        return string.Concat(message.AsSpan(0, end), "…");
    }
}
