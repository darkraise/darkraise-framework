namespace Darkraise.Web;

/// <summary>
/// A host for tests: the thread that creates it is the owner thread, posts and background work wait in one queue until
/// <see cref="RunUntilIdle"/> runs them on that thread in order, and the clock moves only through
/// <see cref="Advance"/> and <see cref="AdvancePerCheck"/>. A test never awaits a page call; it runs the host and then looks at the task:
/// <c>var load = page.LoadAsync(path); host.RunUntilIdle(); Assert.True(load.IsCompletedSuccessfully);</c>.
/// </summary>
public sealed class ManualWebHost : IWebHost
{
    private readonly Queue<Action> _queue = new();
    private readonly int _ownerThread = Environment.CurrentManagedThreadId;
    private readonly List<string> _alerts = [];
    private readonly List<WebFileDownload> _downloads = [];
    private readonly List<string> _confirms = [];
    private readonly List<(string Message, string DefaultText)> _prompts = [];
    private readonly List<string> _resends = [];
    private TimeSpan _now;
    private byte _nextByte;

    /// <inheritdoc/>
    public TimeSpan Now => _now += AdvancePerCheck;

    /// <summary>
    /// Gets or sets how far each reading of <see cref="Now"/> moves the clock, zero by default: a script's deadline then
    /// falls after a fixed number of checks, however fast the machine.
    /// </summary>
    public TimeSpan AdvancePerCheck { get; set; }

    /// <summary>Gets the number of posts and background work items waiting to run.</summary>
    public int PendingCount
    {
        get
        {
            lock (_queue)
                return _queue.Count;
        }
    }

    /// <summary>Gets the text a page's script put on the clipboard last, or null.</summary>
    public string? ClipboardText { get; private set; }

    /// <summary>Gets the messages a page's script showed with <c>alert</c>, in order.</summary>
    public IReadOnlyList<string> Alerts => _alerts;

    /// <summary>Gets the files pages asked to save, in order; none is written.</summary>
    public IReadOnlyList<WebFileDownload> Downloads => _downloads;

    /// <summary>
    /// Gets or sets what runs while a page's file is asked about, with the file: a test does there what a save dialog's
    /// message loop may do.
    /// </summary>
    public Action<WebFileDownload>? DownloadAsked { get; set; }

    /// <summary>
    /// Gets or sets what runs while a page's message box is open, with the message: a test does there what a host's message
    /// loop may do, such as dispatching input, before the script goes on.
    /// </summary>
    public Action<string>? AlertShown { get; set; }

    /// <summary>Gets the questions a page's script asked with <c>confirm</c>, in order.</summary>
    public IReadOnlyList<string> Confirms => _confirms;

    /// <summary>Gets or sets what answers a <c>confirm</c>, given its question; without one it is cancelled.</summary>
    public Func<string, bool>? ConfirmAnswer { get; set; }

    /// <summary>Gets the questions a page's script asked with <c>prompt</c> and the texts it began with, in order.</summary>
    public IReadOnlyList<(string Message, string DefaultText)> Prompts => _prompts;

    /// <summary>
    /// Gets or sets what answers a <c>prompt</c>, given its question and first text; without one it is cancelled.
    /// </summary>
    public Func<string, string, string?>? PromptAnswer { get; set; }

    /// <summary>Gets the addresses of forms that were asked to be sent again, in order.</summary>
    public IReadOnlyList<string> Resends => _resends;

    /// <summary>Gets or sets whether a form may be sent again. Defaults to false, as a user who does not agree.</summary>
    public bool AllowsResend { get; set; }

    /// <summary>Moves the clock forward.</summary>
    /// <param name="time">The time to add; not negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="time"/> is negative.</exception>
    public void Advance(TimeSpan time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(time, TimeSpan.Zero);
        _now += time;
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="callback"/> is null.</exception>
    public void Post(Action callback) => Enqueue(callback);

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="work"/> is null.</exception>
    public void RunBackground(Action work) => Enqueue(work);

    /// <inheritdoc/>
    public bool SetClipboardText(string text)
    {
        ClipboardText = text;
        return true;
    }

    /// <inheritdoc/>
    public void ShowAlert(string message)
    {
        _alerts.Add(message);
        AlertShown?.Invoke(message);
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="file"/> is null.</exception>
    public bool SaveFile(WebFileDownload file)
    {
        ArgumentNullException.ThrowIfNull(file);
        _downloads.Add(file);
        DownloadAsked?.Invoke(file);
        return true;
    }

    /// <inheritdoc/>
    public bool ShowConfirm(string message)
    {
        _confirms.Add(message);
        return ConfirmAnswer?.Invoke(message) ?? false;
    }

    /// <inheritdoc/>
    public string? ShowPrompt(string message, string defaultText)
    {
        _prompts.Add((message, defaultText));
        return PromptAnswer?.Invoke(message, defaultText);
    }

    /// <inheritdoc/>
    public bool ConfirmResend(string address)
    {
        _resends.Add(address);
        QuestionShown?.Invoke();
        return AllowsResend;
    }

    /// <summary>Gets or sets whether a page that wants to keep the user is left. Defaults to true.</summary>
    public bool AllowsLeaving { get; set; } = true;

    /// <summary>Gets or sets what runs while a question of <see cref="ConfirmLeave"/> or <see cref="ConfirmResend"/> is open.</summary>
    public Action? QuestionShown { get; set; }

    /// <summary>Gets how often the user was asked whether to leave a page.</summary>
    public int LeavingQuestions { get; private set; }

    /// <inheritdoc/>
    public bool ConfirmLeave(string address)
    {
        LeavingQuestions++;
        QuestionShown?.Invoke();
        return AllowsLeaving;
    }

    /// <summary>Fills bytes with 0, 1, 2 and so on, going on from the call before, so that a test knows them.</summary>
    /// <param name="bytes">The bytes to fill.</param>
    public void FillRandom(Span<byte> bytes)
    {
        foreach (ref byte b in bytes)
            b = _nextByte++;
    }

    /// <summary>
    /// Runs queued posts and background work, and what they queue in turn, until none remain.
    /// </summary>
    /// <returns>The number of items run.</returns>
    /// <exception cref="InvalidOperationException">Called off the thread that created the host.</exception>
    public int RunUntilIdle()
    {
        if (Environment.CurrentManagedThreadId != _ownerThread)
            throw new InvalidOperationException("RunUntilIdle runs on the thread that created the host.");
        int run = 0;
        while (true)
        {
            Action next;
            lock (_queue)
            {
                if (!_queue.TryDequeue(out next!))
                    return run;
            }
            next();
            run++;
        }
    }

    private void Enqueue(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_queue)
            _queue.Enqueue(action);
    }
}
