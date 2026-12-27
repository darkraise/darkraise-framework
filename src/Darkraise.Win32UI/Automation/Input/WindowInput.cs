using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>
/// Delivers mouse and keyboard input to a window by posting messages to it, without moving the real cursor, pressing
/// real keys or bringing the window to the front. The window may be covered by other windows.
/// </summary>
/// <remarks>
/// Every method checks the window first and throws <see cref="WindowInputException"/> before posting anything when it
/// is destroyed, minimized, not responding, scaled by Windows, or when a point lies outside its client area. Points
/// are in the client coordinates of the window passed in. Not every application honours posted input.
/// </remarks>
public static class WindowInput
{
    /// <summary>
    /// The shortest time a button or key is held, in milliseconds: shorter holds were missed by applications that
    /// poll their input.
    /// </summary>
    public const int MinimumHoldMilliseconds = 40;

    const int DragSteps = 20;
    const int DragStepMilliseconds = 15;
    const string ElevatedMessage = "target window is elevated; run Automator elevated to automate it";

    /// <summary>
    /// Clicks the deepest visible, enabled child of <paramref name="window"/> at <paramref name="clientPoint"/>.
    /// </summary>
    /// <returns>The window that received the messages.</returns>
    /// <exception cref="WindowInputException">
    /// The window cannot take input: a failed check posts nothing, and a failed post comes after the posts before it.
    /// </exception>
    public static WindowHandle Click(
        WindowHandle window,
        AutoPoint clientPoint,
        MouseButton button = MouseButton.Left,
        int clicks = 1,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(clicks, 1);
        cancellationToken.ThrowIfCancellationRequested();
        var sink = WindowInputSink.Current;
        CheckTarget(sink, window.Handle, clientPoint);

        var (target, point) = DeepestChild(sink, window.Handle, clientPoint);
        var flags = ButtonFlags(button);
        var position = Pack(point.X, point.Y);
        var hold = Math.Max(AutomationSettings.Mouse.ClickHoldTime, MinimumHoldMilliseconds);
        var doubleClickClass = (sink.ClassStyle(target) & NativeConstants.CS_DBLCLKS) != 0;

        PostOrThrow(sink, window.Handle, target, NativeConstants.WM_MOUSEMOVE, 0, position);
        for (var i = 0; i < clicks; i++)
        {
            if (i > 0)
                Pause(sink, AutomationSettings.Mouse.ClickSpeed, cancellationToken);
            var down = i % 2 == 1 && doubleClickClass ? flags.DoubleClick : flags.Down;
            PostOrThrow(sink, window.Handle, target, down, flags.WParam, position);
            var up = 0;
            try
            {
                sink.Wait(hold, cancellationToken);
            }
            finally
            {
                up = sink.Post(target, flags.Up, flags.WParam & ~flags.KeyState, position);
            }
            ThrowIfReleaseFailed(sink, window.Handle, target, up);
        }
        return new WindowHandle(target);
    }

    /// <summary>
    /// Drags from <paramref name="from"/> to <paramref name="to"/>. Every message goes to the child found at
    /// <paramref name="from"/>, in its client coordinates, as mouse capture would deliver them. A cancelled drag still
    /// releases the button.
    /// </summary>
    /// <returns>The window that received the messages.</returns>
    /// <exception cref="WindowInputException">
    /// The window cannot take input: a failed check posts nothing, and a failed post comes after the posts before it.
    /// </exception>
    public static WindowHandle Drag(
        WindowHandle window,
        AutoPoint from,
        AutoPoint to,
        MouseButton button = MouseButton.Left,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sink = WindowInputSink.Current;
        CheckTarget(sink, window.Handle, from);
        CheckInside(sink, window.Handle, to);

        var (target, start) = DeepestChild(sink, window.Handle, from);
        var flags = ButtonFlags(button);
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var current = start;

        PostOrThrow(sink, window.Handle, target, NativeConstants.WM_MOUSEMOVE, 0, Pack(start.X, start.Y));
        PostOrThrow(sink, window.Handle, target, flags.Down, flags.WParam, Pack(start.X, start.Y));
        var up = 0;
        try
        {
            for (var k = 1; k <= DragSteps; k++)
            {
                current = new AutoPoint(
                    start.X + (int)Math.Round(dx * k / (double)DragSteps, MidpointRounding.AwayFromZero),
                    start.Y + (int)Math.Round(dy * k / (double)DragSteps, MidpointRounding.AwayFromZero)
                );
                PostOrThrow(sink, window.Handle, target, NativeConstants.WM_MOUSEMOVE, flags.WParam, Pack(current.X, current.Y));
                sink.Wait(DragStepMilliseconds, cancellationToken);
            }
        }
        finally
        {
            up = sink.Post(target, flags.Up, flags.WParam & ~flags.KeyState, Pack(current.X, current.Y));
        }
        ThrowIfReleaseFailed(sink, window.Handle, target, up);
        return new WindowHandle(target);
    }

    /// <summary>Turns the wheel of the deepest child at <paramref name="clientPoint"/> by whole notches.</summary>
    /// <param name="window">The window whose child receives the message.</param>
    /// <param name="clientPoint">The point in <paramref name="window"/>'s client coordinates.</param>
    /// <param name="notches">
    /// Positive turns away from the user (scrolls up), negative towards; 0 runs the checks and posts nothing.
    /// </param>
    /// <returns>The window that would receive the message.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="notches"/> lies outside -273 to 273; nothing was posted.
    /// </exception>
    /// <exception cref="WindowInputException">
    /// The window cannot take input: a failed check posts nothing, and a failed post comes after the posts before it.
    /// </exception>
    public static WindowHandle Wheel(WindowHandle window, AutoPoint clientPoint, int notches)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(notches, MaximumWheelNotches);
        ArgumentOutOfRangeException.ThrowIfLessThan(notches, -MaximumWheelNotches);
        var sink = WindowInputSink.Current;
        CheckTarget(sink, window.Handle, clientPoint);

        var (target, _) = DeepestChild(sink, window.Handle, clientPoint);
        if (notches == 0)
            return new WindowHandle(target);
        var origin = sink.ClientRectOnScreen(window.Handle);
        var delta = (nint)(short)(notches * 120) << 16;
        PostOrThrow(
            sink,
            window.Handle,
            target,
            NativeConstants.WM_MOUSEWHEEL,
            delta,
            Pack(origin.Left + clientPoint.X, origin.Top + clientPoint.Y)
        );
        return new WindowHandle(target);
    }

    /// <summary>
    /// Types <paramref name="text"/> into the key target: one <c>WM_CHAR</c> per UTF-16 code unit, every line break
    /// (<c>\r\n</c>, <c>\n</c> or <c>\r</c>) as one return. Each character is answered by the window's thread before
    /// the next is posted.
    /// </summary>
    /// <returns>
    /// The key target: the focus window of the window's thread when it lies inside the window, else the window.
    /// </returns>
    /// <exception cref="WindowInputException">
    /// The window cannot take input, and nothing was posted; or a post was refused, or the window stopped answering
    /// (<see cref="WindowInputFailure.NotResponding"/>) or closed (<see cref="WindowInputFailure.Destroyed"/>) partway, or
    /// only the key target did (<see cref="WindowInputFailure.ControlGone"/>), after the characters before.
    /// </exception>
    public static WindowHandle SendText(WindowHandle window, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        var sink = WindowInputSink.Current;
        CheckWindow(sink, window.Handle);
        var target = KeyTarget(sink, window.Handle);
        PostText(sink, window.Handle, target, text, cancellationToken);
        return new WindowHandle(target);
    }

    /// <summary>
    /// Sends a key-sequence expression, in the grammar of <see cref="Keyboard.SendKeys"/>, to the key target. Each key
    /// is held for at least <see cref="MinimumHoldMilliseconds"/>; quoted text goes as <see cref="SendText"/>. A Ctrl,
    /// Shift or Alt combination marks its modifiers down in the target thread's key state around the posted key; an app
    /// may still ignore it.
    /// </summary>
    /// <returns>
    /// The key target: the focus window of the window's thread when it lies inside the window, else the window.
    /// </returns>
    /// <exception cref="ArgumentException">The expression is malformed; nothing was posted.</exception>
    /// <exception cref="NotSupportedException">The expression holds the Win key; nothing was posted.</exception>
    /// <exception cref="WindowInputException">
    /// The window cannot take input, or the foreground window belongs to its thread while the expression holds a
    /// combination. Nothing was posted when the check failed before the first step; a later combination can fail with
    /// <see cref="WindowInputFailure.SameThreadCombination"/> after earlier keys were posted. With
    /// <see cref="WindowInputFailure.KeysNotTaken"/>, the window did not take a combination in time, or its thread's key
    /// state could not be set; with <see cref="WindowInputFailure.KeyStateNotRestored"/>, it could not be put back; with
    /// <see cref="WindowInputFailure.Destroyed"/>, the window is gone, which the keys themselves can cause. Keys that close
    /// only the key target, as Ctrl+W can, are taken; <see cref="WindowInputFailure.ControlGone"/> says that more were to
    /// follow. The keys before it were posted. When another exception is in flight, a key state not put back sets
    /// <see cref="KeyStateNotRestoredData"/> in its <see cref="Exception.Data"/> instead.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was cancelled. A combination stopped while its key is held first waits up to
    /// <see cref="StopWaitMilliseconds"/> for the window to take the key, and sets <see cref="KeysNotTakenData"/> when it
    /// does not, unless the window or the key target is gone.
    /// </exception>
    public static WindowHandle SendKeys(WindowHandle window, string expression, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expression);
        var actions = KeyExpression.ParseSequence(expression);
        if (KeyExpressions.HoldsWin(actions))
            throw new NotSupportedException("Windows-key combinations go to Windows, not to a window, and cannot be posted.");
        cancellationToken.ThrowIfCancellationRequested();
        var sink = WindowInputSink.Current;
        CheckWindow(sink, window.Handle);
        var target = KeyTarget(sink, window.Handle);
        if (actions.Any(action => action is KeyComboAction { Modifiers: not ModifierKeys.None }))
            CheckOtherThreadForeground(sink, window.Handle);

        foreach (var action in actions)
        {
            switch (action)
            {
                case KeyComboAction { Modifiers: ModifierKeys.None } key:
                    PressKey(sink, window.Handle, target, key.Key, cancellationToken);
                    break;
                case KeyComboAction combination:
                    PressCombination(sink, window.Handle, target, combination, cancellationToken);
                    break;
                case KeyPressAction press:
                    for (var i = 0; i < press.Count; i++)
                        PressKey(sink, window.Handle, target, press.Key, cancellationToken);
                    break;
                case KeyTextAction text:
                    PostText(sink, window.Handle, target, text.Text, cancellationToken);
                    break;
            }
        }
        return new WindowHandle(target);
    }

    /// <summary>
    /// Whether <paramref name="window"/> itself holds its thread's keyboard focus, as the window of a Chromium, Electron
    /// or Qt app does after a click inside it: keys that <see cref="SendText"/> and <see cref="SendKeys"/> return the
    /// window for then reach the app. False when a control inside it has the focus, and when nothing in it has.
    /// </summary>
    public static bool HoldsFocus(WindowHandle window) =>
        !window.IsNull && WindowInputSink.Current.FocusWindow(window.Handle) == window.Handle;

    static nint KeyTarget(WindowInputSink sink, nint window)
    {
        var focus = sink.FocusWindow(window);
        // A bounded walk: a reparenting race must not loop forever.
        for (var (hwnd, steps) = (focus, 0); hwnd != 0 && steps < 64; hwnd = sink.Parent(hwnd), steps++)
        {
            if (hwnd == window)
                return focus;
        }
        return window;
    }

    static void PostText(WindowInputSink sink, nint window, nint target, string text, CancellationToken cancellationToken)
    {
        var speed = AutomationSettings.Keyboard.TextSpeed;
        for (var i = 0; i < text.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ch = text[i];
            if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                i++;
            else if (ch == '\n')
                ch = '\r';
            PostOrThrow(sink, window, target, NativeConstants.WM_CHAR, ch, 1);
            // An app that hands characters on to another thread as they arrive was seen to reorder a burst of them, so
            // each one is answered, and a moment passes, before the next goes.
            if (!sink.RoundTrip(target, RoundTripBudgetMilliseconds, cancellationToken) && NotTaken(sink, window, target))
                throw NotResponding();
            Pause(sink, Math.Max(speed, MinimumCharGapMilliseconds), cancellationToken);
        }
    }

    const int MinimumCharGapMilliseconds = 10;

    static void PressKey(WindowInputSink sink, nint window, nint target, KeyCode key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hold = Math.Max(AutomationSettings.Keyboard.KeySpeed, MinimumHoldMilliseconds);
        var down = KeyLParam(key);
        PostOrThrow(sink, window, target, NativeConstants.WM_KEYDOWN, (nint)key, down);
        var up = 0;
        try
        {
            sink.Wait(hold, cancellationToken);
        }
        finally
        {
            up = sink.Post(target, NativeConstants.WM_KEYUP, (nint)key, (nint)(down | KeyUpBits));
        }
        ThrowIfReleaseFailed(sink, window, target, up);
    }

    /// <summary>
    /// Presses a Ctrl, Shift or Alt combination by marking the modifiers down in the target thread's key state around
    /// the posted key. The state stays marked until two round trips after the key-down have returned, so the window
    /// reads the modifiers while it handles the key; a combination stopped while its key is held waits for them too, up
    /// to <see cref="StopWaitMilliseconds"/>. The state is restored and the thread detached on every path.
    /// </summary>
    static void PressCombination(
        WindowInputSink sink,
        nint window,
        nint target,
        KeyComboAction combination,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Re-checked per combination: the owner may have moved into a window of the target's thread mid-sequence.
        CheckOtherThreadForeground(sink, window);
        // Another sender restoring its own snapshot of this thread's key state would undo or leak these marks.
        var thread = sink.ThreadOf(window);
        using var keyState = sink.LockKeyState(thread, cancellationToken);
        // The owner's window can share the target's key state through an attached input queue; re-checked under the lock
        // because the owner may have switched windows while this sender waited for it.
        CheckActiveWindowNotForeground(sink, thread);
        if (!sink.Attach(window, true))
            throw KeysNotTaken("The window's thread could not be attached to set the modifier keys.");

        byte[]? saved = null;
        Exception? inFlight = null;
        var released = false;
        try
        {
            saved = sink.GetKeyState() ?? throw KeysNotTaken("The key state of the window's thread could not be read.");
            var marked = (byte[])saved.Clone();
            MarkDown(marked, combination.Modifiers);
            if (!sink.SetKeyState(marked))
            {
                saved = null;
                throw KeysNotTaken("The modifier keys could not be set in the window's thread.");
            }

            var alt = combination.Modifiers.HasFlag(ModifierKeys.Alt);
            // Windows sends system keys for Alt only while Ctrl is up; Ctrl+Alt (AltGr) keys arrive as plain keys.
            var system = alt && !combination.Modifiers.HasFlag(ModifierKeys.Ctrl);
            var down = (nint)(KeyLParam(combination.Key) | (alt ? ContextBit : 0));
            var key = (nint)combination.Key;
            var posted = false;
            var up = 0;
            try
            {
                PostOrThrow(sink, window, target, system ? NativeConstants.WM_SYSKEYDOWN : NativeConstants.WM_KEYDOWN, key, down);
                posted = true;
                sink.Wait(Math.Max(AutomationSettings.Keyboard.KeySpeed, MinimumHoldMilliseconds), cancellationToken);
                if (
                    !AwaitTwoRoundTrips(sink, target, RoundTripBudgetMilliseconds, cancellationToken)
                    && NotTaken(sink, window, target)
                )
                    throw KeysNotTaken("The window did not take the keys in time.");
            }
            catch (OperationCanceledException stopped) when (posted)
            {
                // Restored at once, the state would let the window read the posted key with its modifiers up.
                if (
                    !AwaitTwoRoundTrips(sink, target, StopWaitMilliseconds, CancellationToken.None)
                    && IsStillThere(sink, window, target)
                    && sink.Exists(target)
                )
                    stopped.Data[KeysNotTakenData] = true;
                throw;
            }
            finally
            {
                if (posted)
                    up = sink.Post(
                        target,
                        system ? NativeConstants.WM_SYSKEYUP : NativeConstants.WM_KEYUP,
                        key,
                        (nint)(down | KeyUpBits)
                    );
            }
            ThrowIfReleaseFailed(sink, window, target, up);
        }
        catch (Exception error)
        {
            inFlight = error;
            throw;
        }
        finally
        {
            var restored = saved is null || Restore(sink, saved, combination.Modifiers);
            released = sink.Attach(window, false) && restored;
            // A cleanup failure must not hide the exception in flight, so it is marked on that exception instead.
            if (!released && inFlight is not null)
                inFlight.Data[KeyStateNotRestoredData] = true;
        }
        if (!released)
            throw new WindowInputException(
                WindowInputFailure.KeyStateNotRestored,
                "The key state of the window's thread could not be put back after a combination."
            );
    }

    // A thread retrieves sent messages before posted ones, so two answered round trips show the window came back to
    // its message loop after the key-down: a heuristic, not proof it read the key. Both share the budget.
    static bool AwaitTwoRoundTrips(WindowInputSink sink, nint target, int budgetMs, CancellationToken cancellationToken)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (!sink.RoundTrip(target, budgetMs, cancellationToken))
            return false;
        var left = budgetMs - (int)clock.ElapsedMilliseconds;
        return left > 0 && sink.RoundTrip(target, left, cancellationToken);
    }

    // Windows destroys a window's controls before the window itself, so one that is closing still exists for a moment after
    // its control is gone. A round trip to it ends once it is destroyed, or is answered when only the control has closed.
    static bool IsStillThere(WindowInputSink sink, nint window, nint target)
    {
        if (target != window && !sink.Exists(target))
            sink.RoundTrip(window, StopWaitMilliseconds, CancellationToken.None);
        return sink.Exists(window);
    }

    // For a target that did not answer. A control that is gone while its window lives on was closed by the input, as a tab
    // is by Ctrl+W, and can receive nothing more, so nothing arrives late.
    static bool NotTaken(WindowInputSink sink, nint window, nint target)
    {
        if (!IsStillThere(sink, window, target))
            throw Destroyed();
        return sink.Exists(target);
    }

    static void CheckOtherThreadForeground(WindowInputSink sink, nint window)
    {
        // Marking modifiers in a thread's key state would leak them into the owner's typing in a window of that thread.
        if (sink.ForegroundThread() == sink.ThreadOf(window))
            throw new WindowInputException(
                WindowInputFailure.SameThreadCombination,
                "A key combination cannot be sent while the foreground window belongs to the window's thread."
            );
    }

    static void CheckActiveWindowNotForeground(WindowInputSink sink, uint thread)
    {
        var active = sink.ActiveWindowOf(thread);
        if (active != 0 && active == sink.ForegroundWindow())
            throw new WindowInputException(
                WindowInputFailure.SameThreadCombination,
                "A key combination cannot be sent while the foreground window belongs to the window's thread."
            );
    }

    static void MarkDown(byte[] state, ModifierKeys modifiers)
    {
        foreach (var key in MarkedKeys(modifiers))
            state[(int)key] |= KeyDownBit;
    }

    // Both the generic and the left key: some frameworks read the sided keys.
    static IEnumerable<KeyCode> MarkedKeys(ModifierKeys modifiers)
    {
        if (modifiers.HasFlag(ModifierKeys.Ctrl))
        {
            yield return KeyCode.Control;
            yield return KeyCode.LControl;
        }
        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            yield return KeyCode.Shift;
            yield return KeyCode.LShift;
        }
        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            yield return KeyCode.Alt;
            yield return KeyCode.LAlt;
        }
    }

    // Writing the whole snapshot back would also undo what changed in the thread meanwhile, such as Caps Lock toggled by
    // the owner, so only the keys this sender marked are put back.
    static bool Restore(WindowInputSink sink, byte[] saved, ModifierKeys modifiers)
    {
        var current = sink.GetKeyState();
        if (current is null)
            return sink.SetKeyState(saved);
        foreach (var key in MarkedKeys(modifiers))
            current[(int)key] = saved[(int)key];
        return sink.SetKeyState(current);
    }

    static WindowInputException KeysNotTaken(string message) => new(WindowInputFailure.KeysNotTaken, message);

    static WindowInputException NotResponding() => new(WindowInputFailure.NotResponding, "The window is not responding.");

    static WindowInputException Destroyed() => new(WindowInputFailure.Destroyed, "The window no longer exists.");

    const int RoundTripBudgetMilliseconds = 2000;

    // The most notches one wheel message carries: 273 × 120 is the largest multiple of 120 a short holds.
    const int MaximumWheelNotches = 273;

    /// <summary>
    /// The longest single wait for a window's answer; a round trip waits in slices this long so a stop is seen between
    /// them.
    /// </summary>
    public const int RoundTripSliceMilliseconds = 50;

    /// <summary>
    /// How long a combination stopped while its key is held still waits for the window to take the key before it puts the
    /// key state back. When the control that had the key is gone by then, its window gets as long again to close.
    /// </summary>
    public const int StopWaitMilliseconds = 500;

    /// <summary>
    /// The key of <see cref="Exception.Data"/> set to <c>true</c> on an exception from a combination when the key state of
    /// the window's thread could not be put back, so a modifier may still read as held there.
    /// </summary>
    public const string KeyStateNotRestoredData = "Darkraise.KeyStateNotRestored";

    /// <summary>
    /// The key of <see cref="Exception.Data"/> set to <c>true</c> on the <see cref="OperationCanceledException"/> of a
    /// combination stopped while its key was held when its key target still exists but did not take the key within
    /// <see cref="StopWaitMilliseconds"/>.
    /// </summary>
    public const string KeysNotTakenData = "Darkraise.KeysNotTaken";
    const byte KeyDownBit = 0x80;
    const long ContextBit = 1L << 29;

    /// <summary>Repeat count 1, the scan code in bits 16-23 and the extended bit 24.</summary>
    internal static nint KeyLParam(KeyCode key)
    {
        var scan = NativeMethods.MapVirtualKeyW((uint)key, 0) & 0xFF;
        var extended = Keyboard.IsExtendedKey(key) ? 1u << 24 : 0;
        return (nint)(1 | (scan << 16) | extended);
    }

    /// <summary>The previous-state (30) and transition (31) bits of a key-up.</summary>
    internal const long KeyUpBits = 0xC0000000L;

    static void CheckTarget(WindowInputSink sink, nint window, AutoPoint clientPoint)
    {
        CheckWindow(sink, window);
        CheckInside(sink, window, clientPoint);
    }

    static void CheckWindow(WindowInputSink sink, nint window)
    {
        if (window == 0 || !sink.Exists(window))
            throw Destroyed();
        if (sink.IsMinimized(window))
            throw new WindowInputException(WindowInputFailure.Minimized, "The window is minimized.");
        if (sink.IsHung(window))
            throw NotResponding();
        if (sink.IsScaled(window))
            throw new WindowInputException(WindowInputFailure.Scaled, "The window is scaled by Windows on its monitor.");
    }

    static void CheckInside(WindowInputSink sink, nint window, AutoPoint clientPoint)
    {
        var client = sink.ClientRectOnScreen(window);
        if (clientPoint.X < 0 || clientPoint.Y < 0 || clientPoint.X >= client.Width || clientPoint.Y >= client.Height)
            throw new WindowInputException(
                WindowInputFailure.OutsideClientArea,
                $"The point {clientPoint.X}, {clientPoint.Y} lies outside the window's client area."
            );
    }

    /// <summary>
    /// Descends from <paramref name="window"/> to the deepest child at the point, one step at a time, refusing a mirrored
    /// window on the way.
    /// </summary>
    static (nint Target, AutoPoint Point) DeepestChild(WindowInputSink sink, nint window, AutoPoint clientPoint)
    {
        var current = window;
        var point = clientPoint;
        while (true)
        {
            // A mirrored window's client x runs from its right edge, so a point measured from the left would land elsewhere.
            if (new WindowHandle(current).IsLaidOutRightToLeft)
                throw new WindowInputException(
                    WindowInputFailure.RightToLeft,
                    "The window is laid out right to left, so a point in it cannot be reached."
                );
            var child = sink.ChildAt(current, point);
            if (child == 0 || child == current)
                return (current, point);
            var parentOrigin = sink.ClientRectOnScreen(current);
            var childOrigin = sink.ClientRectOnScreen(child);
            point = new AutoPoint(point.X + parentOrigin.Left - childOrigin.Left, point.Y + parentOrigin.Top - childOrigin.Top);
            current = child;
        }
    }

    static void PostOrThrow(WindowInputSink sink, nint window, nint target, uint message, nint wParam, nint lParam) =>
        ThrowIfFailed(sink, window, target, sink.Post(target, message, wParam, lParam));

    // A release is posted from a finally block and checked after it, so an exception already in flight wins. One whose
    // press closed only the control has nowhere to go: nothing is left there to hold the key or button.
    static void ThrowIfReleaseFailed(WindowInputSink sink, nint window, nint target, int error)
    {
        if (error != NativeMethods.ERROR_INVALID_WINDOW_HANDLE || !IsStillThere(sink, window, target))
            ThrowIfFailed(sink, window, target, error);
    }

    static void ThrowIfFailed(WindowInputSink sink, nint window, nint target, int error)
    {
        switch (error)
        {
            case 0:
                return;
            case NativeMethods.ERROR_ACCESS_DENIED:
                throw new WindowInputException(WindowInputFailure.AccessDenied, ElevatedMessage);
            case NativeMethods.ERROR_INVALID_WINDOW_HANDLE:
                throw IsStillThere(sink, window, target)
                    ? new WindowInputException(
                        WindowInputFailure.ControlGone,
                        "The control that was to get the input no longer exists, though its window does."
                    )
                    : Destroyed();
            case NativeMethods.ERROR_NOT_ENOUGH_QUOTA:
                throw new WindowInputException(
                    WindowInputFailure.NotResponding,
                    "The window is not responding: its message queue is full."
                );
            default:
                throw new System.ComponentModel.Win32Exception(error);
        }
    }

    static void Pause(WindowInputSink sink, int ms, CancellationToken cancellationToken)
    {
        if (ms > 0)
            sink.Wait(ms, cancellationToken);
    }

    internal static nint Pack(int low, int high) => (nint)(((high & 0xFFFF) << 16) | (low & 0xFFFF));

    readonly record struct Buttons(uint Down, uint Up, uint DoubleClick, nint WParam, nint KeyState);

    static Buttons ButtonFlags(MouseButton button) =>
        button switch
        {
            MouseButton.Right => new(
                NativeConstants.WM_RBUTTONDOWN,
                NativeConstants.WM_RBUTTONUP,
                NativeConstants.WM_RBUTTONDBLCLK,
                NativeMethods.MK_RBUTTON,
                NativeMethods.MK_RBUTTON
            ),
            MouseButton.Middle => new(
                NativeConstants.WM_MBUTTONDOWN,
                NativeConstants.WM_MBUTTONUP,
                NativeConstants.WM_MBUTTONDBLCLK,
                NativeMethods.MK_MBUTTON,
                NativeMethods.MK_MBUTTON
            ),
            MouseButton.X1 => new(
                NativeMethods.WM_XBUTTONDOWN,
                NativeMethods.WM_XBUTTONUP,
                NativeMethods.WM_XBUTTONDBLCLK,
                ((nint)NativeConstants.XBUTTON1 << 16) | NativeMethods.MK_XBUTTON1,
                NativeMethods.MK_XBUTTON1
            ),
            MouseButton.X2 => new(
                NativeMethods.WM_XBUTTONDOWN,
                NativeMethods.WM_XBUTTONUP,
                NativeMethods.WM_XBUTTONDBLCLK,
                ((nint)NativeConstants.XBUTTON2 << 16) | NativeMethods.MK_XBUTTON2,
                NativeMethods.MK_XBUTTON2
            ),
            _ => new(
                NativeConstants.WM_LBUTTONDOWN,
                NativeConstants.WM_LBUTTONUP,
                NativeConstants.WM_LBUTTONDBLCLK,
                NativeMethods.MK_LBUTTON,
                NativeMethods.MK_LBUTTON
            ),
        };
}
