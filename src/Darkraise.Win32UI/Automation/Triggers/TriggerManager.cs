using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Triggers;

/// <summary>
/// Central trigger management. Manages hotkey, window, autotext, and mouse triggers on a message thread of its own.
/// </summary>
/// <remarks>
/// <para>
/// Triggers can be added and removed before and while the loop runs. While it runs, a change is applied on the
/// message thread and the call returns once it has been, so a trigger is live when <c>Add…</c> returns and gone when
/// <c>Remove…</c> returns; a change the thread does not take within 5 seconds throws <see cref="TimeoutException"/>.
/// </para>
/// <para>
/// Hooks are installed when the first trigger needing them arrives and removed when the last one leaves. A hook that
/// fails to install makes <c>Add…</c> throw <see cref="AutomationException"/> and leaves the trigger out, and makes
/// <see cref="Run"/> and <see cref="RunAsync"/> throw it, ending the loop. Hooks are also installed afresh when the
/// system resumes from sleep.
/// </para>
/// </remarks>
public sealed class TriggerManager : IDisposable
{
    readonly List<HotkeyTrigger> _hotkeyTriggers = [];
    readonly List<WindowTrigger> _windowTriggers = [];
    readonly List<AutotextTrigger> _autotextTriggers = [];
    readonly List<MouseTrigger> _mouseTriggers = [];
    readonly object _triggerLock = new();
    readonly TriggerOptions _options;
    readonly TriggerEnvironment _environment;
    readonly ConcurrentQueue<Action> _actionQueue = new();
    readonly ConcurrentQueue<PendingChange> _changes = new();
    readonly AutoResetEvent _wake = new(false);

    volatile IDisposable? _keyboardHook;
    volatile IDisposable? _mouseHook;
    volatile IDisposable? _winEventHook;
    Thread? _messageThread;
    uint _messageThreadId;
    int _loopThreadId;
    int _running; // 0 = not running, 1 = running; accessed via Interlocked
    volatile bool _loopAlive;
    bool _disposed;
    int _waitCount;
    volatile bool _isWaiting;
    volatile HashSet<object> _inScope = new(ReferenceEqualityComparer.Instance);
    nint _foreground;
    volatile IReadOnlyList<AutoRect> _monitors = [];
    nint _displayWindow;
    long _nextReinstall;
    int _hookInstallCount;
    volatile bool _disabled;
    int _pauses;
    readonly HashSet<KeyCode> _swallowedDowns = []; // hook thread only
    readonly object _holdLock = new();
    readonly List<KeyboardHookData> _held = [];
    readonly List<Expansion> _expansions = [];
    bool _holding;
    bool _draining;
    const long HoldLimitMilliseconds = 1000;
    long _holdDeadline;

    const string DisplayWindowClass = "Darkraise.TriggerManager";
    const uint WM_POWERBROADCAST = 0x0218;
    const int PBT_APMRESUMESUSPEND = 0x0007;
    const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    static readonly NativeMethods.WndProc DisplayWindowProc = OnDisplayWindowMessage;
    static readonly ConcurrentDictionary<nint, TriggerManager> DisplayWindows = new();
    static int _displayClassRegistered;

    // Autotext state
    readonly List<char> _typedChars = [];
    readonly object _typedCharsLock = new();

    /// <summary>Whether triggers are globally disabled.</summary>
    public bool Disabled
    {
        get => _disabled;
        set
        {
            if (value)
                Interlocked.Increment(ref _pauses);
            _disabled = value;
        }
    }

    public TriggerManager()
        : this(new TriggerOptions()) { }

    public TriggerManager(TriggerOptions options)
        : this(options, TriggerEnvironment.Default) { }

    internal TriggerManager(TriggerOptions options, TriggerEnvironment environment)
    {
        _options = options;
        _environment = environment;
    }

    internal int WaitCount => Volatile.Read(ref _waitCount);

    internal bool IsWaiting => _isWaiting;

    internal bool KeyboardHookInstalled => _keyboardHook is not null;

    internal bool MouseHookInstalled => _mouseHook is not null;

    internal bool WinEventHookInstalled => _winEventHook is not null;

    internal TimeSpan ChangeTimeout { get; set; } = TimeSpan.FromSeconds(5);

    internal int HookInstallCount => Volatile.Read(ref _hookInstallCount);

    internal TimeSpan HookReinstallInterval { get; set; } = TimeSpan.FromMinutes(10);

    internal nint DisplayWindow => _displayWindow;

    internal void RefreshMonitors()
    {
        try
        {
            _monitors = _environment.Monitors();
        }
        catch (Exception ex)
        {
            AutomationFaults.Report("Trigger monitor list", ex);
        }
    }

    /// <summary>Adds a hotkey trigger.</summary>
    public HotkeyTrigger AddHotkey(KeyCode key, ModifierKeys modifiers, Action action) => AddHotkey(key, modifiers, action, null);

    /// <summary>Adds a hotkey trigger that fires only while a window in <paramref name="scope"/> is in the foreground.</summary>
    /// <remarks>Give the scope here: a <see cref="HotkeyTrigger.Scope"/> set after adding takes effect only at the next foreground change.</remarks>
    public HotkeyTrigger AddHotkey(KeyCode key, ModifierKeys modifiers, Action action, TriggerScope? scope)
    {
        var trigger = new HotkeyTrigger(key, modifiers, action) { Scope = scope };
        Add(_hotkeyTriggers, trigger);
        return trigger;
    }

    /// <summary>Removes a hotkey trigger.</summary>
    public bool RemoveHotkey(HotkeyTrigger trigger) => Remove(_hotkeyTriggers, trigger);

    /// <summary>Adds a window trigger.</summary>
    public WindowTrigger AddWindow(
        WindowTriggerEvent triggerEvent,
        Action<WindowHandle> action,
        string? name = null,
        string? className = null,
        string? programName = null
    )
    {
        var trigger = new WindowTrigger(triggerEvent, name, className, programName, action);
        Add(_windowTriggers, trigger);
        return trigger;
    }

    /// <summary>Removes a window trigger.</summary>
    public bool RemoveWindow(WindowTrigger trigger) => Remove(_windowTriggers, trigger);

    /// <summary>Adds an autotext trigger.</summary>
    public AutotextTrigger AddAutotext(string text, string replacement, AutotextOptions flags = AutotextOptions.None)
    {
        var trigger = new AutotextTrigger(text, replacement, flags);
        Add(_autotextTriggers, trigger);
        return trigger;
    }

    /// <summary>Adds an autotext trigger with action.</summary>
    public AutotextTrigger AddAutotext(string text, Action action, AutotextOptions flags = AutotextOptions.None)
    {
        var trigger = new AutotextTrigger(text, action, flags);
        Add(_autotextTriggers, trigger);
        return trigger;
    }

    /// <summary>Adds an autotext trigger with a scope or a postfix of its own.</summary>
    /// <remarks>
    /// Set <see cref="AutotextTrigger.Scope"/> before adding: set later, it takes effect only at the next foreground change.
    /// </remarks>
    public AutotextTrigger AddAutotext(AutotextTrigger trigger)
    {
        Add(_autotextTriggers, trigger);
        return trigger;
    }

    /// <summary>Removes an autotext trigger.</summary>
    public bool RemoveAutotext(AutotextTrigger trigger) => Remove(_autotextTriggers, trigger);

    /// <summary>Adds a mouse trigger.</summary>
    public MouseTrigger AddMouse(MouseTrigger trigger)
    {
        Add(_mouseTriggers, trigger);
        return trigger;
    }

    /// <summary>Removes a mouse trigger.</summary>
    public bool RemoveMouse(MouseTrigger trigger) => Remove(_mouseTriggers, trigger);

    /// <summary>
    /// Runs the trigger loop on a background thread and blocks the caller until <see cref="Stop"/> is called from
    /// another thread. Returns at once when the loop is already running.
    /// </summary>
    /// <exception cref="AutomationException">A hook failed to install; the loop has ended.</exception>
    public void Run() => Start()?.Join();

    /// <summary>Starts the trigger loop on a background thread and returns once it runs with its hooks installed.</summary>
    /// <exception cref="AutomationException">A hook failed to install; the loop has ended.</exception>
    public void RunAsync() => Start();

    /// <summary>Stops the trigger processing loop.</summary>
    public void Stop()
    {
        Interlocked.Exchange(ref _running, 0);
        // The loop may not have a message queue yet; the event reaches it either way.
        if (!_disposed)
            _wake.Set();
        var tid = _messageThreadId;
        if (tid != 0)
            NativeMethods.PostThreadMessageW(tid, NativeConstants.WM_QUIT, 0, 0);
        // An action on the message thread (UseThreadPool = false) that stops its own manager cannot wait for that
        // thread: the loop ends, and uninstalls its hooks, once the action returns.
        if (_messageThread is { } thread && thread != Thread.CurrentThread)
            thread.Join(5000);
        _messageThread = null;
        _messageThreadId = 0;
    }

    internal void EnqueueForTest(Action action)
    {
        _actionQueue.Enqueue(action);
        _wake.Set();
    }

    Thread? Start()
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return null;

        var start = new LoopStart();
        var thread = new Thread(() => MessageLoop(start)) { IsBackground = true, Name = "TriggerManager" };
        _messageThread = thread;
        thread.Start();
        start.Ready.Task.Wait();
        if (start.Error is not { } error)
            return thread;

        thread.Join();
        _messageThread = null;
        Interlocked.Exchange(ref _running, 0);
        ExceptionDispatchInfo.Throw(error);
        return null;
    }

    void MessageLoop(LoopStart start)
    {
        _messageThreadId = NativeMethods.GetCurrentThreadId();
        _loopThreadId = Environment.CurrentManagedThreadId;
        // Creates the thread's message queue, so a WM_QUIT posted from now on is not lost.
        NativeMethods.PeekMessageW(out _, 0, 0, 0, NativeConstants.PM_NOREMOVE);
        CreateDisplayWindow();
        RefreshMonitors();
        _nextReinstall = _environment.Milliseconds() + (long)HookReinstallInterval.TotalMilliseconds;
        try
        {
            lock (_triggerLock)
            {
                SyncHooks();
                _foreground = _environment.Foreground();
                RefreshScopes();
                _loopAlive = true;
            }
        }
        catch (Exception ex)
        {
            UninstallHooks();
            DestroyDisplayWindow();
            _messageThreadId = 0;
            start.Error = ex;
            start.Ready.TrySetResult();
            return;
        }
        start.Ready.TrySetResult();

        try
        {
            while (Volatile.Read(ref _running) == 1)
            {
                // Windows does not always raise EVENT_SYSTEM_FOREGROUND, which would leave a scope following the window
                // before. Checked before the pump, so a key whose hook message woke the loop meets the new scope.
                if (_winEventHook is not null && _environment.Foreground() is var foreground && foreground != _foreground)
                    OnForegroundChanged(foreground);
                if (!PumpMessages())
                    break;

                ApplyChanges();
                RunTimers();
                while (_actionQueue.TryDequeue(out var action))
                    ExecuteAction(action);

                if (Volatile.Read(ref _running) == 0)
                    break;
                Wait(WaitTimeout());
            }
        }
        finally
        {
            lock (_triggerLock)
                _loopAlive = false;
            ApplyChanges();
            UninstallHooks();
            ReleaseHeld();
            DestroyDisplayWindow();
        }
    }

    // Hook callbacks run inside this call: low-level hooks are delivered as sent messages.
    bool PumpMessages()
    {
        while (NativeMethods.PeekMessageW(out var msg, 0, 0, 0, NativeConstants.PM_REMOVE))
        {
            if (msg.message == NativeConstants.WM_QUIT)
            {
                Interlocked.Exchange(ref _running, 0);
                return false;
            }
            NativeMethods.TranslateMessage(in msg);
            NativeMethods.DispatchMessageW(in msg);
        }
        return true;
    }

    uint WaitTimeout()
    {
        var deadline = _keyboardHook is null && _mouseHook is null ? long.MaxValue : _nextReinstall;
        lock (_triggerLock)
        {
            foreach (var trigger in _mouseTriggers)
            {
                if (trigger.Enabled && !trigger.FiredThisVisit && trigger.VisitStart is { } start)
                    deadline = Math.Min(deadline, start + (long)trigger.Dwell.TotalMilliseconds);
            }
        }
        return TimeoutUntil(deadline, _environment.Milliseconds());
    }

    static uint TimeoutUntil(long deadline, long now) =>
        deadline == long.MaxValue ? NativeConstants.INFINITE : (uint)Math.Clamp(deadline - now, 0, int.MaxValue);

    void RunTimers()
    {
        var now = _environment.Milliseconds();
        if (now >= _nextReinstall)
        {
            ReinstallHooks();
            _nextReinstall = now + (long)HookReinstallInterval.TotalMilliseconds;
        }
        CheckDwell();
    }

    // Windows silently removes a low-level hook whose callback once ran too long; a fresh hook recovers it.
    void ReinstallHooks()
    {
        lock (_triggerLock)
        {
            _keyboardHook = Reinstall(_keyboardHook, () => _environment.KeyboardHook(OnKeyboardEvent), "Keyboard trigger hook");
            _mouseHook = Reinstall(_mouseHook, () => _environment.MouseHook(OnMouseEvent), "Mouse trigger hook");
        }
    }

    IDisposable? Reinstall(IDisposable? hook, Func<IDisposable> install, string source)
    {
        if (hook is null)
            return null;
        try
        {
            var fresh = Counted(install());
            hook.Dispose();
            return fresh;
        }
        catch (Exception ex)
        {
            AutomationFaults.Report(source, ex);
            return hook;
        }
    }

    IDisposable Counted(IDisposable hook)
    {
        Interlocked.Increment(ref _hookInstallCount);
        return hook;
    }

    void CreateDisplayWindow()
    {
        if (Interlocked.Exchange(ref _displayClassRegistered, 1) == 0)
        {
            var windowClass = new WNDCLASS { LpfnWndProc = DisplayWindowProc, LpszClassName = DisplayWindowClass };
            NativeMethods.RegisterClassW(ref windowClass);
        }

        // Top-level, because message-only windows receive no broadcasts such as WM_DISPLAYCHANGE.
        _displayWindow = NativeMethods.CreateWindowExW(
            NativeConstants.WS_EX_TOOLWINDOW,
            DisplayWindowClass,
            null,
            NativeConstants.WS_POPUP,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0
        );
        if (_displayWindow != 0)
            DisplayWindows[_displayWindow] = this;
        else
            AutomationFaults.Report(
                "Trigger display window",
                new AutomationException(
                    $"CreateWindowExW failed (Win32 error {Marshal.GetLastWin32Error()}); monitor changes are not followed."
                )
            );
    }

    void DestroyDisplayWindow()
    {
        if (_displayWindow == 0)
            return;
        DisplayWindows.TryRemove(_displayWindow, out _);
        NativeMethods.DestroyWindow(_displayWindow);
        _displayWindow = 0;
    }

    static nint OnDisplayWindowMessage(nint hwnd, uint message, nint wParam, nint lParam)
    {
        if (message == NativeConstants.WM_DISPLAYCHANGE && DisplayWindows.TryGetValue(hwnd, out var manager))
            manager.RefreshMonitors();
        // Inferred, not measured: Windows can drop a low-level hook while the machine sleeps, and a fresh hook recovers
        // it as it does after a timeout.
        else if (
            message == WM_POWERBROADCAST
            && (int)wParam is PBT_APMRESUMEAUTOMATIC or PBT_APMRESUMESUSPEND
            && DisplayWindows.TryGetValue(hwnd, out manager)
        )
            manager.ReinstallHooks();
        return NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
    }

    void Wait(uint timeout)
    {
        var handle = _wake.SafeWaitHandle.DangerousGetHandle();
        Interlocked.Increment(ref _waitCount);
        _isWaiting = true;
        var result = NativeMethods.MsgWaitForMultipleObjectsEx(
            1,
            ref handle,
            timeout,
            NativeConstants.QS_ALLINPUT,
            NativeConstants.MWMO_INPUTAVAILABLE
        );
        _isWaiting = false;
        // WAIT_FAILED returns at once; without a pause a persistent failure would spin the loop.
        if (result == uint.MaxValue)
            Thread.Sleep(10);
    }

    void Add<T>(List<T> list, T trigger)
        where T : class =>
        Change(
            () =>
            {
                list.Add(trigger);
                if (!_loopAlive)
                    return;
                try
                {
                    SyncHooks();
                }
                catch
                {
                    list.Remove(trigger);
                    SyncHooks();
                    throw;
                }
                if (
                    trigger
                    is HotkeyTrigger { Scope: not null }
                        or AutotextTrigger { Scope: not null }
                        or MouseTrigger { Scope: not null }
                )
                    RefreshScopes();
            },
            abandonOnTimeout: true
        );

    bool Remove<T>(List<T> list, T trigger)
        where T : class
    {
        var removed = false;
        Change(
            () =>
            {
                removed = list.Remove(trigger);
                if (removed && _loopAlive)
                    SyncHooks();
            },
            abandonOnTimeout: false
        );
        return removed;
    }

    // A timed-out add is dropped, since its caller never got the trigger to remove it; a timed-out remove still applies.
    void Change(Action apply, bool abandonOnTimeout)
    {
        PendingChange change;
        lock (_triggerLock)
        {
            if (!_loopAlive || Environment.CurrentManagedThreadId == _loopThreadId)
            {
                apply();
                return;
            }
            // Queued under the lock, so the loop cannot end between this check and the enqueue and miss it.
            change = new PendingChange(apply, abandonOnTimeout);
            _changes.Enqueue(change);
        }
        _wake.Set();
        if (!change.Done.Task.Wait(ChangeTimeout))
        {
            // Under the lock the loop either has applied the change or will see it abandoned, never both.
            lock (_triggerLock)
            {
                if (!change.Done.Task.IsCompleted)
                {
                    change.Abandoned = change.AbandonOnTimeout;
                    throw new TimeoutException(
                        $"The trigger loop did not apply the change within {ChangeTimeout.TotalSeconds:0.###} seconds."
                    );
                }
            }
        }
        if (change.Error is { } error)
            ExceptionDispatchInfo.Throw(error);
    }

    void ApplyChanges()
    {
        while (_changes.TryDequeue(out var change))
        {
            lock (_triggerLock)
            {
                if (change.Abandoned)
                    continue;
                try
                {
                    change.Apply();
                }
                catch (Exception ex)
                {
                    change.Error = ex;
                }
                change.Done.TrySetResult();
            }
        }
    }

    void SyncHooks()
    {
        _keyboardHook = Sync(
            _keyboardHook,
            _hotkeyTriggers.Count > 0 || _autotextTriggers.Count > 0,
            () =>
            {
                ForgetTypedText();
                return Counted(_environment.KeyboardHook(OnKeyboardEvent));
            }
        );
        _mouseHook = Sync(_mouseHook, _mouseTriggers.Count > 0, () => Counted(_environment.MouseHook(OnMouseEvent)));
        // The other triggers follow the foreground window for their scopes, and an autotext for the end of the typed text.
        _winEventHook = Sync(
            _winEventHook,
            _windowTriggers.Count > 0 || _hotkeyTriggers.Count > 0 || _autotextTriggers.Count > 0 || _mouseTriggers.Count > 0,
            () => _environment.WinEventHook(OnWinEvent)
        );
    }

    static IDisposable? Sync(IDisposable? hook, bool needed, Func<IDisposable> install)
    {
        if (needed)
            return hook ?? install();
        hook?.Dispose();
        return null;
    }

    void UninstallHooks()
    {
        _keyboardHook?.Dispose();
        _keyboardHook = null;
        _mouseHook?.Dispose();
        _mouseHook = null;
        _winEventHook?.Dispose();
        _winEventHook = null;
    }

    internal bool OnKeyboardEvent(KeyboardHookData data)
    {
        // A key whose down was swallowed has its up swallowed too, even if triggers were paused in between; another
        // down of that key first means its up was missed.
        if (_swallowedDowns.Remove(data.Key) && data.IsKeyUp)
            return true;
        if (!data.IsInjected && HoldIfExpanding(data))
            return true;
        if (Disabled)
        {
            ForgetTypedText();
            return false;
        }
        bool blocked = false;

        // Snapshot trigger lists under lock to avoid race conditions
        HotkeyTrigger[] hotkeySnapshot;
        AutotextTrigger[] autotextSnapshot;
        lock (_triggerLock)
        {
            hotkeySnapshot = [.. _hotkeyTriggers];
            autotextSnapshot = [.. _autotextTriggers];
        }

        // Check hotkey triggers (only on key down)
        if (!data.IsKeyUp)
        {
            ModifierKeys? modifiers = null;
            var inScope = _inScope;
            foreach (var trigger in hotkeySnapshot)
            {
                if (!trigger.Enabled || trigger.Key != data.Key)
                    continue;
                modifiers ??= _environment.Modifiers();
                if (trigger.Modifiers != modifiers)
                    continue;
                if (trigger.Scope is not null && !inScope.Contains(trigger))
                    continue;

                _actionQueue.Enqueue(trigger.Action);
                if (!trigger.ShareEvent)
                    blocked = true;
            }
        }

        if (blocked)
        {
            // The application never receives a blocked key, so it is no typed text for an autotext either.
            _swallowedDowns.Add(data.Key);
            return true;
        }
        if (autotextSnapshot.Length == 0)
            ForgetTypedText();
        if (autotextSnapshot.Length == 0 || data.IsKeyUp)
            return false;

        // The ending comes first: keyboard layouts resolve Space, Tab and Enter to characters too.
        if (
            IsPostfixKey(data.Key)
            && (_environment.Modifiers() & (ModifierKeys.Ctrl | ModifierKeys.Alt | ModifierKeys.Win)) == 0
            && MatchAutotext(autotextSnapshot, ending: true) is { } ended
        )
        {
            if ((ended.Flags & AutotextOptions.DontErase) != 0)
                return false;
            _swallowedDowns.Add(data.Key);
            return true;
        }

        var typedChar = _environment.TypedChar(data);
        if (typedChar.HasValue)
        {
            lock (_typedCharsLock)
            {
                _typedChars.Add(typedChar.Value);
                if (_typedChars.Count > 100)
                    _typedChars.RemoveRange(0, 50);
            }
            MatchAutotext(autotextSnapshot, ending: false);
        }
        else if (data.Key is KeyCode.Back)
        {
            lock (_typedCharsLock)
            {
                if (_typedChars.Count > 0)
                    _typedChars.RemoveAt(_typedChars.Count - 1);
            }
        }
        else if (IsResetKey(data.Key))
            ForgetTypedText();

        return false;
    }

    // Also when keys go by unread: what stands before the caret is then unknown, and an expansion would erase that instead.
    void ForgetTypedText()
    {
        lock (_typedCharsLock)
            _typedChars.Clear();
    }

    // ending: whether an ending key was pressed, which completes Character and Key triggers; otherwise a character
    // was typed, which completes None triggers.
    AutotextTrigger? MatchAutotext(AutotextTrigger[] triggers, bool ending)
    {
        string typed;
        lock (_typedCharsLock)
            typed = new string(_typedChars.ToArray());

        var inScope = _inScope;
        foreach (var trigger in triggers)
        {
            if (!trigger.Enabled || (trigger.Postfix != AutotextPostfix.None) != ending)
                continue;

            var comparison =
                (trigger.Flags & AutotextOptions.MatchCase) != 0 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (!typed.EndsWith(trigger.Text, comparison))
                continue;
            if (trigger.Scope is not null && !inScope.Contains(trigger))
                continue;

            ForgetTypedText();

            var erase = (trigger.Flags & AutotextOptions.DontErase) == 0 ? trigger.Text.Length : 0;
            var replacement = trigger.Replacement;
            var action = trigger.Action;
            var expansion = BeginHold(trigger.Text);
            _actionQueue.Enqueue(() =>
            {
                try
                {
                    if (erase > 0)
                        _environment.Erase(erase);

                    if (action is not null)
                        action();
                    else
                        Keyboard.SendText(replacement);
                }
                finally
                {
                    EndHold(expansion);
                }
            });
            return trigger;
        }
        return null;
    }

    Expansion BeginHold(string text)
    {
        var expansion = new Expansion(text);
        lock (_holdLock)
        {
            _holding = true;
            _expansions.Add(expansion);
            RestartHoldLimit();
        }
        return expansion;
    }

    bool HoldIfExpanding(KeyboardHookData data)
    {
        lock (_holdLock)
        {
            if (_holding && _environment.Milliseconds() >= _holdDeadline)
                StopWaiting();
            if (!_holding && !(data.IsKeyUp && IsPressHeldLast(data.Key)))
                return false;
            _held.Add(data);
            return true;
        }
    }

    // Passed ahead of its own held press, a release would leave the key down once that press goes out. When the held events
    // of the key end with a release, the press that this release belongs to has passed them already.
    bool IsPressHeldLast(KeyCode key)
    {
        var last = _held.FindLastIndex(held => held.Key == key);
        return last >= 0 && !_held[last].IsKeyUp;
    }

    // What the hold waits for has overrun, and the keyboard must not freeze behind it. An expansion is no longer waited
    // for, but the key just pressed still goes out behind the held ones: passing them, the release of a held Shift would
    // come before its press. Only when nothing held goes out either, because a replay does not return or the drain has
    // not started, do keys pass those still held, all but the release of a press that is among them.
    void StopWaiting()
    {
        _holding = _expansions.Count > 0;
        var fault = _holding
            ? $"Expanding {string.Join(", ", _expansions)} takes over {HoldLimitMilliseconds} ms; keys are no longer held for it."
            : $"No held key has gone out for {HoldLimitMilliseconds} ms; later keys no longer wait behind the held ones.";
        _expansions.Clear();
        RestartHoldLimit();
        _actionQueue.Enqueue(() =>
        {
            DrainHeld();
            // Not in the hook callback this runs in: Windows removes a hook that answers late.
            AutomationFaults.Report("Autotext hold", new TimeoutException(fault));
        });
    }

    void RestartHoldLimit() => _holdDeadline = _environment.Milliseconds() + HoldLimitMilliseconds;

    // An expansion that StopWaiting gave up on is not in the list, so its end takes nothing from a later one's hold.
    void EndHold(Expansion expansion)
    {
        lock (_holdLock)
        {
            // With the last one gone the hold waits for the replays, which have the limit to themselves.
            if (_expansions.Remove(expansion) && _expansions.Count == 0)
                RestartHoldLimit();
        }
        DrainHeld();
    }

    // One drain runs at a time, one key per lock check: a replayed key can complete another trigger, and its
    // expansion must start before any later held key goes out. That relies on SendInput returning only once the hook has
    // seen the key, which no test shows. The hold ends only on an empty check made under the lock the hook appends under,
    // so no key can arrive between the last replay and the end of the hold. _draining is cleared under that lock too, not
    // in a finally: until it ran, the drain of an expansion that ends meanwhile would be turned away. A key stays in _held
    // until its replay has returned, so that its release waits for it.
    void DrainHeld()
    {
        lock (_holdLock)
        {
            if (_draining)
                return;
            _draining = true;
        }
        while (true)
        {
            KeyboardHookData next;
            lock (_holdLock)
            {
                if (_expansions.Count > 0)
                {
                    _draining = false;
                    return;
                }
                if (_held.Count == 0)
                {
                    _holding = false;
                    _draining = false;
                    return;
                }
                next = _held[0];
                RestartHoldLimit();
            }
            try
            {
                _environment.Replay(next);
            }
            catch (Exception ex)
            {
                AutomationFaults.Report("Autotext hold replay", ex);
            }
            lock (_holdLock)
                _held.RemoveAt(0);
        }
    }

    internal void ReleaseHeld()
    {
        lock (_holdLock)
            _expansions.Clear();
        DrainHeld();
    }

    internal bool OnMouseEvent(MouseHookData data)
    {
        if (Disabled)
            return false;
        bool blocked = false;

        MouseTrigger[] mouseSnapshot;
        lock (_triggerLock)
            mouseSnapshot = [.. _mouseTriggers];

        ModifierKeys? modifiers = null;
        var inScope = _inScope;
        ScreenEdge? zone = null;
        var zoneRead = false;
        long now = 0;
        foreach (var trigger in mouseSnapshot)
        {
            if (!trigger.Enabled)
                continue;

            switch (trigger.Event)
            {
                case MouseTriggerEvent.Click when data.IsLeftDown && trigger.Button == MouseButton.Left:
                case MouseTriggerEvent.Click when data.IsRightDown && trigger.Button == MouseButton.Right:
                case MouseTriggerEvent.Click when data.IsMiddleDown && trigger.Button == MouseButton.Middle:
                    modifiers ??= _environment.Modifiers();
                    if (trigger.Modifiers == modifiers && (trigger.Scope is null || inScope.Contains(trigger)))
                    {
                        _actionQueue.Enqueue(trigger.Action);
                        if (!trigger.ShareEvent)
                            blocked = true;
                    }
                    break;

                // Never blocked: the cursor still has to reach the edge.
                case MouseTriggerEvent.Edge when data.IsMove && trigger.Edge.HasValue:
                    if (!zoneRead)
                    {
                        zone = ZoneAt(data.Position, _monitors);
                        now = _environment.Milliseconds();
                        zoneRead = true;
                    }
                    TrackVisit(trigger, zone == trigger.Edge, now);
                    break;

                case MouseTriggerEvent.Wheel when data.IsWheel:
                    modifiers ??= _environment.Modifiers();
                    if (trigger.Modifiers == modifiers)
                    {
                        _actionQueue.Enqueue(trigger.Action);
                        if (!trigger.ShareEvent)
                            blocked = true;
                    }
                    break;
            }
        }

        return blocked;
    }

    void TrackVisit(MouseTrigger trigger, bool there, long now)
    {
        if (!there)
        {
            trigger.VisitStart = null;
            trigger.FiredThisVisit = false;
            return;
        }
        var pauses = Volatile.Read(ref _pauses);
        if (trigger.VisitPauses != pauses)
        {
            trigger.VisitStart = null;
            trigger.FiredThisVisit = false;
            trigger.VisitPauses = pauses;
        }
        trigger.VisitStart ??= now;
        if (trigger.Dwell <= TimeSpan.Zero && !trigger.FiredThisVisit)
            FireEdge(trigger);
    }

    void FireEdge(MouseTrigger trigger)
    {
        trigger.FiredThisVisit = true;
        _actionQueue.Enqueue(trigger.Action);
    }

    internal void CheckDwell()
    {
        MouseTrigger[] snapshot;
        lock (_triggerLock)
            snapshot = [.. _mouseTriggers];

        var disabled = Disabled;
        var now = _environment.Milliseconds();
        foreach (var trigger in snapshot)
        {
            if (disabled)
            {
                // No move is tracked while disabled, so the visit could never end; forget it rather than wake for it.
                trigger.VisitStart = null;
                trigger.FiredThisVisit = false;
            }
            else if (trigger.VisitPauses != Volatile.Read(ref _pauses))
            {
                trigger.VisitStart = null;
                trigger.FiredThisVisit = false;
            }
            else if (
                trigger.Enabled
                && !trigger.FiredThisVisit
                && trigger.VisitStart is { } start
                && now - start >= (long)trigger.Dwell.TotalMilliseconds
            )
            {
                FireEdge(trigger);
            }
        }
    }

    // A move the hook reports past the screen is read at the nearest point of the nearest monitor.
    internal static ScreenEdge? ZoneAt(AutoPoint point, IReadOnlyList<AutoRect> monitors)
    {
        AutoRect? home = null;
        var at = point;
        var best = long.MaxValue;
        foreach (var monitor in monitors)
        {
            if (monitor.Width <= 0 || monitor.Height <= 0)
                continue;
            var nearest = new AutoPoint(
                Math.Clamp(point.X, monitor.Left, monitor.Right - 1),
                Math.Clamp(point.Y, monitor.Top, monitor.Bottom - 1)
            );
            long dx = nearest.X - point.X;
            long dy = nearest.Y - point.Y;
            var distance = dx * dx + dy * dy;
            if (distance < best)
            {
                best = distance;
                home = monitor;
                at = nearest;
            }
        }
        if (home is not { } screen)
            return null;

        var left = at.X == screen.Left && !Covered(at.X - 1, at.Y, monitors);
        var right = at.X == screen.Right - 1 && !Covered(at.X + 1, at.Y, monitors);
        var top = at.Y == screen.Top && !Covered(at.X, at.Y - 1, monitors);
        var bottom = at.Y == screen.Bottom - 1 && !Covered(at.X, at.Y + 1, monitors);
        return (left, right, top, bottom) switch
        {
            (true, _, true, _) => ScreenEdge.TopLeft,
            (_, true, true, _) => ScreenEdge.TopRight,
            (true, _, _, true) => ScreenEdge.BottomLeft,
            (_, true, _, true) => ScreenEdge.BottomRight,
            (true, _, _, _) => ScreenEdge.Left,
            (_, true, _, _) => ScreenEdge.Right,
            (_, _, true, _) => ScreenEdge.Top,
            (_, _, _, true) => ScreenEdge.Bottom,
            _ => null,
        };
    }

    static bool Covered(int x, int y, IReadOnlyList<AutoRect> monitors)
    {
        foreach (var monitor in monitors)
        {
            if (monitor.Contains(x, y))
                return true;
        }
        return false;
    }

    internal void OnWinEvent(uint eventType, nint hwnd, int idObject, int idChild)
    {
        // The hooked range also reports carets, cursors and other parts of windows; only whole windows matter here.
        if (hwnd == 0 || idObject != NativeConstants.OBJID_WINDOW || idChild != NativeConstants.CHILDID_SELF)
            return;

        if (eventType == NativeConstants.EVENT_SYSTEM_FOREGROUND)
            OnForegroundChanged(hwnd);
        else if (eventType == NativeConstants.EVENT_OBJECT_NAMECHANGE && hwnd == _foreground)
            RefreshScopes();

        if (Disabled)
            return;

        WindowTrigger[] windowSnapshot;
        lock (_triggerLock)
            windowSnapshot = [.. _windowTriggers];

        var window = new WindowHandle(hwnd);
        foreach (var trigger in windowSnapshot)
        {
            if (!trigger.Enabled || !Fires(trigger.Event, eventType) || !trigger.MatchesWindow(window))
                continue;

            _actionQueue.Enqueue(() => trigger.Action(window));

            if (trigger.Event is WindowTriggerEvent.ActiveOnce or WindowTriggerEvent.VisibleOnce)
                trigger.Enabled = false;
        }
    }

    static bool Fires(WindowTriggerEvent triggerEvent, uint eventType) =>
        (triggerEvent, eventType) switch
        {
            (WindowTriggerEvent.Active, NativeConstants.EVENT_SYSTEM_FOREGROUND) => true,
            (WindowTriggerEvent.ActiveOnce, NativeConstants.EVENT_SYSTEM_FOREGROUND) => true,
            (WindowTriggerEvent.ActiveCreated, NativeConstants.EVENT_SYSTEM_FOREGROUND) => true,
            (WindowTriggerEvent.Visible, NativeConstants.EVENT_OBJECT_SHOW) => true,
            (WindowTriggerEvent.VisibleOnce, NativeConstants.EVENT_OBJECT_SHOW) => true,
            (WindowTriggerEvent.VisibleCreated, NativeConstants.EVENT_OBJECT_SHOW) => true,
            (WindowTriggerEvent.NameChanged, NativeConstants.EVENT_OBJECT_NAMECHANGE) => true,
            (WindowTriggerEvent.Destroyed, NativeConstants.EVENT_OBJECT_DESTROY) => true,
            _ => false,
        };

    internal void OnForegroundChanged(nint hwnd)
    {
        // Text typed in the window before is not in this one, so expanding it here would erase something else.
        if (hwnd != _foreground)
            ForgetTypedText();
        _foreground = hwnd;
        RefreshScopes();
    }

    // Runs on the message thread. TriggerScope.Matches reads window text and looks the process up, which is too slow
    // for a hook callback: Windows removes a low-level hook whose callback keeps exceeding LowLevelHooksTimeout.
    void RefreshScopes()
    {
        (object Trigger, TriggerScope? Scope)[] triggers;
        lock (_triggerLock)
        {
            triggers =
            [
                .. _hotkeyTriggers.Select(trigger => (trigger, trigger.Scope)),
                .. _autotextTriggers.Select(trigger => (trigger, trigger.Scope)),
                .. _mouseTriggers.Select(trigger => (trigger, trigger.Scope)),
            ];
        }

        var window = new WindowHandle(_foreground);
        var inScope = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var (trigger, scope) in triggers)
        {
            if (scope is not null && scope.Matches(window))
                inScope.Add(trigger);
        }
        _inScope = inScope;
    }

    internal int DrainActionsForTest()
    {
        var count = 0;
        while (_actionQueue.TryDequeue(out var action))
        {
            SafeExecute(action);
            count++;
        }
        return count;
    }

    void ExecuteAction(Action action)
    {
        if (_options.UseThreadPool)
            ThreadPool.QueueUserWorkItem(_ => SafeExecute(action));
        else
            SafeExecute(action);
    }

    // A user action throwing on a bare threadpool work item would terminate the process.
    static void SafeExecute(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            AutomationFaults.Report("Trigger action", ex);
        }
    }

    static bool IsPostfixKey(KeyCode key) => key is KeyCode.Space or KeyCode.Tab or KeyCode.Enter;

    static bool IsResetKey(KeyCode key) =>
        key
            is KeyCode.Escape
                or KeyCode.Left
                or KeyCode.Right
                or KeyCode.Up
                or KeyCode.Down
                or KeyCode.Home
                or KeyCode.End
                or KeyCode.PageUp
                or KeyCode.PageDown;

    public void Dispose()
    {
        if (_disposed)
            return;
        var thread = _messageThread;
        Stop();
        _disposed = true;
        // A loop that did not stop in time may still be waiting on the event.
        if (thread is null || !thread.IsAlive)
            _wake.Dispose();
        GC.SuppressFinalize(this);
    }

    sealed class Expansion(string text)
    {
        public override string ToString() => $"\"{text}\"";
    }

    sealed class PendingChange(Action apply, bool abandonOnTimeout)
    {
        public Action Apply { get; } = apply;

        public bool AbandonOnTimeout { get; } = abandonOnTimeout;

        public bool Abandoned { get; set; }

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Exception? Error { get; set; }
    }

    sealed class LoopStart
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Exception? Error { get; set; }
    }
}
