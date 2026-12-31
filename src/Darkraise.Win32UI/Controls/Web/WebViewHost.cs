using System.Diagnostics;
using Darkraise.Web;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Automation.Dialog;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;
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
        ShowBox = (text, title, type) => NativeMethods.MessageBoxW(_owner(), text, title, type);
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

    // Test seams: where the user puts a file (null: nowhere), given the name the page suggests; and how the user is told
    // that it could not be written.
    internal Func<string, string?>? AskWhere { get; set; }

    internal Action<string>? TellFailure { get; set; }

    internal Func<KeyCode, bool> IsPressed { get; set; } = Keyboard.IsPressed;

    internal TimeSpan KeyWait { get; set; } = TimeSpan.FromSeconds(3);

    internal Func<bool> DeliverKeys { get; set; } = KeyMessages.Deliver;

    // How a message box is shown, by its text, caption and style.
    internal Func<string, string, uint, int> ShowBox { get; set; }

    // A page can have a file saved, a form sent again or a message shown while the user holds Enter down: the key's repeats
    // would answer the dialog, so it opens once the key is up and its messages have gone to the page, and not at all for one
    // that stays down.
    private bool AreKeysReleased()
    {
        long start = Stopwatch.GetTimestamp();
        while (DeliverKeys() || IsPressed(KeyCode.Enter) || IsPressed(KeyCode.Space))
        {
            if (Stopwatch.GetElapsedTime(start) > KeyWait)
                return false;
            Thread.Sleep(10);
        }
        return true;
    }

    public bool SaveFile(WebFileDownload file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!AreKeysReleased())
            return true;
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

    // The page's own words, so the caption says whose they are.
    internal const string DefaultCaption = "Message from the page";

    internal Func<string> Caption { get; set; } = () => DefaultCaption;

    // The themed prompt grows with its question, whose length is the page's to choose: its buttons stay on the screen.
    private const int PromptLines = 12;
    private const int PromptCharacters = 600;

    public void ShowAlert(string message)
    {
        if (AreKeysReleased())
            ShowBox(message, Caption(), 0);
    }

    public bool ShowConfirm(string message) =>
        AreKeysReleased() && ShowBox(message, Caption(), NativeMethods.MB_OKCANCEL) == NativeMethods.IDOK;

    // The answer that sends nothing is the default, and the one given while a held key would press a button.
    public bool ConfirmResend(string address) =>
        AreKeysReleased()
        && ShowBox(
            ResendQuestion(address),
            "Send the form again",
            NativeMethods.MB_OKCANCEL | NativeMethods.MB_DEFBUTTON2 | NativeMethods.MB_ICONWARNING
        ) == NativeMethods.IDOK;

    public bool ConfirmLeave(string address) =>
        AreKeysReleased()
        && ShowBox(
            "What you entered on this page may not be saved.\n\nLeave the page?",
            "Leave the page",
            NativeMethods.MB_OKCANCEL | NativeMethods.MB_ICONWARNING
        ) == NativeMethods.IDOK;

    // The server alone: a page chooses the rest of its form's address.
    private static string ResendQuestion(string address)
    {
        WebOrigin origin = WebOrigin.Of(address);
        string origins = origin.ToString();
        string server = origin.IsOpaque ? "a server" : origins[(origins.IndexOf("://", StringComparison.Ordinal) + 3)..];
        return $"This page was made from a form that you sent to {server} before. To show it again the form has to be sent again, "
            + "and what it did is then done twice.\n\nSend it again?";
    }

    public string? ShowPrompt(string message, string defaultText) =>
        AreKeysReleased() ? ThemedDialogs.Prompt(PromptQuestion(message), Caption(), defaultText) : null;

    internal static string PromptQuestion(string message)
    {
        int end = Math.Min(message.Length, PromptCharacters);
        int lines = 1;
        for (int i = 0; i < end; i++)
            if (EndsLine(message, i) && ++lines > PromptLines)
                end = i;
        if (end == message.Length)
            return message;
        if (end > 0 && (char.IsHighSurrogate(message[end - 1]) || message[end - 1] is '\r' && message[end] is '\n'))
            end--;
        return string.Concat(message.AsSpan(0, end), "…");
    }

    // Every character DirectWrite breaks a line at; a CR LF pair is one break.
    private static bool EndsLine(string text, int at) =>
        text[at] is '\n' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029'
        || text[at] is '\r' && !(at + 1 < text.Length && text[at + 1] is '\n');
}
