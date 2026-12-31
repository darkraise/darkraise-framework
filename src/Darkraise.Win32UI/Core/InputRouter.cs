namespace Darkraise.Win32UI.Core;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Routes mouse and keyboard input from a Window's HWND to visual tree nodes.
/// </summary>
internal sealed partial class InputRouter
{
    private readonly Window _window;
    internal Control? HoveredControl => _hoveredControl;
    private Control? _hoveredControl;
    private Control? _pressedControl;
    private Control? _capturedControl;

    // Set while OnMouseDown is being dispatched from HandleMouseDown so SetFocus can record that the
    // handler redirected focus. A same-control redirect (re-focusing the control that already holds
    // focus) leaves FocusedControl unchanged, so the post-dispatch "did OnMouseDown claim focus?"
    // check can't decide by comparing FocusedControl to its pre-dispatch value — it must know whether
    // SetFocus actually ran during the dispatch.
    private bool _dispatchingMouseDown;
    private bool _focusRedirectedDuringMouseDown;

    // Focus-scope stack — while non-empty, HandleTabKey's Tab/Shift+Tab traversal is confined to
    // the topmost scope's subtree instead of the whole window, trapping keyboard focus inside an
    // open overlay. Pushers today: ModalDialog and Drawer (their root, on open); DatePicker (its
    // grid proxy, on an Alt+Down/F4 keyboard open); and Popover (itself, the moment a click focuses
    // one of its children — overlays.md: "Tab cycles within the popover; it does not tunnel back
    // into the page while open"). Each entry also owns the FocusedControl captured right before the
    // push, to restore on pop — this replaces what used to be a separate _restoreFocus field
    // duplicated on every overlay control.
    // HostsDetachedFocus marks a scope that placed focus on content living OUTSIDE the Parent tree
    // (see PushFocusScopeForPlacedFocus) — it is what lets PopFocusScope tell "focus stranded on my
    // detached content" from "app code moved focus somewhere I must not override".
    private readonly List<(Control Scope, Control? Restore, bool HostsDetachedFocus)> _focusScopes = [];

    // Owner-scoped Esc dismissal stack — every open Popover-family popup and every root MenuPopup
    // chain (Menu/ContextMenu/TabControl overflow) registers here via PushOverlay on open and
    // PopOverlay on close, in open order (most-recently-opened last). Living on InputRouter — one
    // instance per Window — is what scopes it BY OWNER: a second Window's overlays live on that
    // Window's own router and never appear here, so Esc on one window can't eat another's overlay.
    private readonly List<IDismissibleOverlay> _openOverlays = [];

    // §6 ring visibility follows the input modality, but PopFocusScope's callers (IsOpen setters)
    // don't know what input closed their overlay — the router does: whichever entry point ran
    // last. Keyboard-driven closes (Esc on a dialog, Enter committing a menu item) then restore
    // focus WITH the ring, mouse-driven closes (close-X click) without, matching the explicit
    // focusVisible arguments the direct SetFocus paths already pass.
    private bool _lastInputWasKeyboard;

    private const int VkEscape = 0x1B;
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;

    public InputRouter(Window window)
    {
        _window = window;
    }

    /// <summary>Currently focused control in this window.</summary>
    public Control? FocusedControl { get; internal set; }

    /// <summary>
    /// Bracket a mouse-down dispatch made OUTSIDE this router, so the caller can apply the same
    /// post-dispatch focus rule <see cref="HandleMouseDown"/> applies to its own clicks. A Popover's
    /// popup is a separate HWND with its own WM_LBUTTONDOWN and never reaches
    /// <see cref="HandleMouseDown"/>, so without this it cannot tell that the handler it just
    /// dispatched to moved focus itself — and would overwrite the redirect.
    /// </summary>
    /// <returns>
    /// The redirect flag as it stood on entry, to hand back to <see cref="EndExternalMouseDown"/>.
    /// Saving and restoring keeps the bracket safe against nesting — content's OnMouseDown can pump
    /// a nested message loop (<c>DialogModalHost.Run</c>) and let a main-window click run inside it,
    /// which would otherwise leave this bracket reporting the INNER click's answer.
    /// </returns>
    internal bool BeginExternalMouseDown()
    {
        bool prior = _focusRedirectedDuringMouseDown;
        _dispatchingMouseDown = true;
        _focusRedirectedDuringMouseDown = false;
        return prior;
    }

    /// <summary>
    /// End a <see cref="BeginExternalMouseDown"/> bracket. Returns <c>true</c> when the dispatched
    /// handler redirected focus, meaning the caller must NOT apply its own click focus.
    /// </summary>
    /// <param name="priorRedirected">The value <see cref="BeginExternalMouseDown"/> returned.</param>
    internal bool EndExternalMouseDown(bool priorRedirected)
    {
        _dispatchingMouseDown = false;
        bool redirected = _focusRedirectedDuringMouseDown;
        _focusRedirectedDuringMouseDown = priorRedirected;
        return redirected;
    }

    /// <summary>Capture all mouse input to a specific control (for drag operations).</summary>
    public void Capture(Control control)
    {
        _capturedControl = control;
        TakeNativeCapture();
        SyncGestureState();
    }

    // Windows captures the mouse for a window's handle. A window without one, as in a test, only notes which control has it.
    private void TakeNativeCapture()
    {
        if (_window.Handle != IntPtr.Zero)
            NativeMethods.SetCapture(_window.Handle);
    }

    private void DropNativeCapture()
    {
        if (_window.Handle != IntPtr.Zero)
            NativeMethods.ReleaseCapture();
    }

    /// <summary>
    /// Release the capture. The armed press ends with it, without a mouse-up or a click: on a real window the native
    /// release sends WM_CAPTURECHANGED, which ends the press in <see cref="HandleCaptureLost"/> anyway.
    /// </summary>
    public void ReleaseCapture()
    {
        _capturedControl = null;
        DisarmPress();
        DropNativeCapture();
        SyncGestureState();
    }

    /// <summary>
    /// Capture was taken away from this window by something the framework does not own. Unlike
    /// <see cref="ReleaseCapture"/> this does NOT call the native ReleaseCapture — the capture is
    /// already gone — and it tells the captured control, which may be mid-drag and will otherwise
    /// wait forever for a pointer-up that is not coming.
    /// </summary>
    internal void HandleCaptureLost()
    {
        CancelPointerSessionKeepingCapture();
        var lost = _capturedControl;
        _capturedControl = null;
        DisarmPress();
        lost?.OnMouseCaptureLost();
        SyncGestureState();
    }

    /// <summary>
    /// The capture went to a popup this window raised, so the press that took it will never see its
    /// mouse-up here: the press ends without a click, and a pointer session ends without a drop and
    /// without taking the capture back from the popup. A control holding an explicit capture stays
    /// pressed — a handoff does not take that capture from it (see <see cref="Window.NotifyCaptureChanged"/>).
    /// </summary>
    internal void NotifyCaptureHandedOff()
    {
        CancelPointerSessionKeepingCapture();

        if (_pressedControl is not null && _pressedControl == _capturedControl)
            _pressCaptureHeld = false;
        else
            DisarmPress();
        SyncGestureState();
    }

    // The OS capture is already gone (lost, or handed to a popup): the session ends without releasing a capture that
    // now belongs to someone else.
    private void CancelPointerSessionKeepingCapture()
    {
        if (_pointerSession is not { } session)
            return;
        _keepCaptureOnSessionEnd = true;
        try
        {
            session.Cancel();
        }
        finally
        {
            _keepCaptureOnSessionEnd = false;
        }
    }

    // Ends the armed press the way a mouse-up does, without the up or the click: its release will never reach this window.
    private void DisarmPress()
    {
        if (_pressedControl is not null)
        {
            _pressedControl.IsPressed = false;
            _pressedControl = null;
        }
        _pressCaptureHeld = false;
        _pressedButton = null;
    }

    /// <summary>True when <paramref name="control"/> currently owns the mouse capture.</summary>
    internal bool IsCapturedBy(Control control) => _capturedControl == control;

    /// <summary>True while <paramref name="control"/> is the armed press and this window still holds that press's capture.</summary>
    internal bool IsPressHeldBy(Control control) => _pressedControl == control && _pressCaptureHeld;

    /// <summary>
    /// P0.5 seam: whether <paramref name="scope"/> is currently on the focus-scope stack.
    /// <c>_focusScopes</c> holds tuples, not bare controls, so this compares the Scope member.
    /// </summary>
    internal bool HasFocusScope(Control scope)
    {
        for (int i = 0; i < _focusScopes.Count; i++)
        {
            if (_focusScopes[i].Scope == scope)
                return true;
        }
        return false;
    }

    /// <summary>The control holding the mouse capture, or null.</summary>
    internal Control? CapturedControl => _capturedControl;

    /// <summary>
    /// Whether a mouse gesture currently owns this window — an explicit <see cref="Capture"/>, or the
    /// implicit press capture every mouse-down takes. Both count: a drag that never calls Capture (the
    /// node graph is one) owns the window just as completely, and a caller that re-lays the tree out
    /// under it breaks the drag.
    ///
    /// <para>The press counts only while this window still holds the capture it took for it. An armed
    /// control is routinely left behind when a popup takes the capture (its mouse-up is delivered
    /// there instead, which is why a new press un-presses the stale one), and a gesture keyed on the
    /// arming alone would then never end.</para>
    /// </summary>
    internal bool GestureInProgress =>
        _pointerSession is not null || _capturedControl is not null || (_pressedControl is not null && _pressCaptureHeld);

    private bool _gestureNotified;

    // The gesture that owns the pointer (a cross-control drag), or null. See IPointerSession.
    private IPointerSession? _pointerSession;

    internal bool IsPointerSessionActive => _pointerSession is not null;

    // How many times ending a pointer session released the OS capture.
    internal int SessionCaptureReleasesForTest { get; private set; }

    /// <summary>
    /// Hand the pointer to <paramref name="session"/> until <see cref="EndPointerSession"/>. The press that started
    /// the gesture is disarmed, so its control sees no mouse-up or click for it, and a control holding the capture
    /// loses it and hears <see cref="Control.OnMouseCaptureLost"/> (as in <see cref="HandleCaptureLost"/>) before the
    /// session takes the OS capture, so a release it makes there cannot drop the session's. The window keeps the OS
    /// capture, so moves outside it still arrive.
    /// </summary>
    internal void BeginPointerSession(IPointerSession session)
    {
        if (_pointerSession is not null)
            throw new InvalidOperationException("A pointer session is already active.");
        _pointerSessionButton = _pressedButton;
        DisarmPress();
        var lost = _capturedControl;
        _capturedControl = null;
        lost?.OnMouseCaptureLost();
        _pointerSession = session;
        TakeNativeCapture();
        PushOverlay(session);
        SyncGestureState();
    }

    /// <summary>Give the pointer back. A no-op unless <paramref name="session"/> is the active one.</summary>
    internal void EndPointerSession(IPointerSession session)
    {
        if (!ReferenceEquals(_pointerSession, session))
            return;
        _pointerSession = null;
        _pointerSessionButton = null;
        PopOverlay(session);
        if (!_keepCaptureOnSessionEnd)
        {
            DropNativeCapture();
            SessionCaptureReleasesForTest++;
        }
        SyncGestureState();
        RefreshHoverAtCursor();
    }

    /// <summary>
    /// Hold back the gesture-end notification — and with it a deferred zoom change — until
    /// <see cref="ReleaseGestureSync"/>, so a callback running after a gesture's end sees the layout the gesture had.
    /// </summary>
    /// <returns>The hold as it stood on entry, to hand back to <see cref="ReleaseGestureSync"/>.</returns>
    internal bool HoldGestureSync()
    {
        bool prior = _syncDeferred;
        _syncDeferred = true;
        return prior;
    }

    internal void ReleaseGestureSync(bool prior)
    {
        _syncDeferred = prior;
        SyncGestureState();
    }

    private bool _pressCaptureHeld;

    // The button whose press armed _pressedControl, and the one that armed the pointer session's gesture: only its
    // release ends the session. Null when nothing armed the session (a session begun without a press).
    private MouseButton? _pressedButton;
    private MouseButton? _pointerSessionButton;

    // Set while a lost or handed-off capture cancels the pointer session: the capture is gone or belongs to the popup,
    // and releasing it here would take it back.
    private bool _keepCaptureOnSessionEnd;

    // Set for the length of HandleMouseUp: releasing the press capture there sends a synchronous
    // WM_CAPTURECHANGED, and letting that sync the gesture state would end the gesture — and apply a
    // deferred zoom — before the gesture's own OnMouseUp/OnClick handlers have run.
    private bool _syncDeferred;

    private void SyncGestureState()
    {
        if (_syncDeferred)
            return;
        bool inProgress = GestureInProgress;
        if (inProgress == _gestureNotified)
            return;
        _gestureNotified = inProgress;
        _window.NotifyGestureStateChanged(inProgress);
    }

    /// <summary>
    /// The control hover is moving TO, readable only from inside an <see cref="Control.OnMouseLeave"/>
    /// callback and null at every other moment. Hover tracks a single deepest target, so a container
    /// is told it was left even when the pointer merely moved onto one of its own children. A
    /// container whose hover drives chrome spanning its subtree needs to tell those two cases apart,
    /// and only the router knows where hover is headed next.
    /// </summary>
    internal Control? IncomingHoverTarget { get; private set; }

    public void HandleMouseMove(int windowX, int windowY)
    {
        if (_pointerSession is { } session)
        {
            session.PointerMoved(windowX, windowY);
            return;
        }

        var hit = HitTestEngine.HitTest(_window, windowX, windowY);
        var target = _capturedControl ?? hit;

        // Press follows hover — except under explicit capture, where the control owns the
        // whole drag: a resize grip must stay pressed while the cursor runs ahead of it. Hover alone
        // re-presses only while this window still holds the press's capture; a press whose capture is
        // gone has no button down behind it.
        if (_pressedControl is not null)
            _pressedControl.IsPressed = _capturedControl == _pressedControl || (_pressCaptureHeld && hit == _pressedControl);

        // Handle hover enter/leave
        if (target != _hoveredControl)
        {
            LeaveHovered(target);
            _hoveredControl = target;
            UpdatePointerWithin(target);
            EnterHovered();
        }

        // Forward move to target with local coordinates
        if (target is not null)
        {
            var (localX, localY) = ToLocal(target, windowX, windowY);
            target.OnMouseMove(localX, localY);
        }
    }

    // G3: disabled paints its REST colors — never the hover variant. The control is tracked as "current"
    // (so re-entering it is a no-op) but IsHovered/OnMouseEnter are withheld while it's disabled; only a
    // tooltip that asked to show on a disabled target hears the pointer there.
    private void EnterHovered()
    {
        if (_hoveredControl is not { } control)
            return;
        if (control.Enabled)
        {
            control.IsHovered = true;
            control.OnMouseEnter();
        }
        else
            control.RaiseDisabledMouseEntered();
    }

    // Only fire leave on a control that actually received IsHovered — a disabled control never does
    // (above), so it must not get a spurious OnMouseLeave either.
    private void LeaveHovered(Control? next)
    {
        if (_hoveredControl is not { } control)
            return;
        if (control.IsHovered)
        {
            IncomingHoverTarget = next;
            control.IsHovered = false;
            control.OnMouseLeave();
            IncomingHoverTarget = null;
        }
        else
            control.RaiseDisabledMouseExited();
    }

    /// <summary>
    /// <paramref name="control"/> was enabled or disabled. Under a resting pointer that ends the hover it had and
    /// starts the other one, which the next move would not do: the hovered control has not changed. Only for a control
    /// whose tooltip shows while it is disabled; any other keeps the hover it had until the pointer leaves.
    /// </summary>
    internal void HoveredEnabledChanged(Control control)
    {
        if (!ReferenceEquals(control, _hoveredControl) || !control.HearsDisabledHover)
            return;
        LeaveHovered(null);
        if (control.IsVisibleInTree) // a hidden control stays the hovered one until the pointer moves
            EnterHovered();
    }

    /// <summary>
    /// Something in the window was hidden or taken away: a disabled control under the pointer that went with it hears
    /// that the pointer left, or its tooltip would stay over what took its place until the pointer moves.
    /// </summary>
    internal void DisabledHoverMayBeLost()
    {
        if (_hoveredControl is { Enabled: false } control && (control.OwnerWindow is null || !control.IsVisibleInTree))
            control.RaiseDisabledMouseExited();
    }

    /// <summary>
    /// Re-run the hover pipeline at the LIVE cursor position without a real mouse move. Called after a
    /// wheel scroll shifted the content under a stationary pointer (see
    /// <see cref="Window.HandleRetainedMouseWheel"/>): the control/row now under the cursor differs from
    /// the one before the scroll, so both this router's <see cref="HoveredControl"/> and each control's
    /// own internal hover (recomputed inside its <see cref="Control.OnMouseMove"/>) go stale until the
    /// next genuine move. Delegates to <see cref="HandleMouseMove"/> — the same enter/leave +
    /// press-follows-hover + forward-to-target core a real WM_MOUSEMOVE runs — so the G3 disabled-hover
    /// suppression and the captured-control drag semantics are inherited verbatim, with no duplicated block.
    /// A no-op when the window has no HWND (nothing to read a cursor against).
    /// </summary>
    internal void RefreshHoverAtCursor()
    {
        if (TryGetCursorWindowPosition(out int windowX, out int windowY))
            HandleMouseMove(windowX, windowY);
    }

    /// <summary>
    /// Test seam: when set, <see cref="RefreshHoverAtCursor"/> re-delivers hover at these window-local
    /// coordinates instead of the live OS cursor, which is HWND-bound and non-deterministic in a headless
    /// test — the same reason <see cref="HandleTabKey"/> takes explicit modifiers rather than reading
    /// <see cref="NativeMethods.GetKeyState"/>. Null in production, where the real cursor is read below.
    /// </summary>
    internal (int X, int Y)? CursorWindowPositionForTests { get; set; }

    private bool TryGetCursorWindowPosition(out int windowX, out int windowY)
    {
        if (CursorWindowPositionForTests is { } forced)
        {
            (windowX, windowY) = forced;
            return true;
        }

        windowX = 0;
        windowY = 0;
        if (_window.Handle == IntPtr.Zero)
            return false;
        if (!InputState.GetCursorPos(out var pt))
            return false;
        NativeMethods.ScreenToClient(_window.Handle, ref pt);
        windowX = _window.ToLogical(pt.X);
        windowY = _window.ToLogical(pt.Y);
        return true;
    }

    public void HandleMouseDown(MouseButton button, int windowX, int windowY)
    {
        DisarmAlt();
        _lastInputWasKeyboard = _dispatchingKeyPointer;

        // A second button pressed during a pointer session cancels it, and the press goes nowhere.
        if (_pointerSession is { } session)
        {
            session.Cancel();
            return;
        }

        var target = _capturedControl ?? HitTestEngine.HitTest(_window, windowX, windowY);
        if (target is null)
            return;

        // A disabled control absorbs the click (no fall-through to what's behind it) but
        // doesn't press, focus, or fire — matching WPF's IsEnabled=false input semantics.
        if (!target.Enabled)
            return;

        // Middle-click routes OnMouseDown (so a consumer like TabControl.CloseOnMiddleClick can act)
        // but must not arm the press flash, grab capture, or steal keyboard focus: no click fires for
        // it (HandleMouseUp gates OnClick to Left), so those would be a visible side-effect on any
        // focusable control the pointer happens to be over.
        // A second button pressed while another button's press still holds the capture joins that press rather than
        // replacing it: only the arming button's release ends it.
        bool armsPress = button != MouseButton.Middle && !(_pressedControl is not null && _pressCaptureHeld);

        if (armsPress)
        {
            // A stale armed control (capture stolen by a popup, so its mouse-up never reached us)
            // must un-press before a new press arms.
            if (_pressedControl is not null && _pressedControl != target)
                _pressedControl.IsPressed = false;

            _pressedControl = target;
            _pressedButton = button;
            target.IsPressed = true;

            // Capture so the matching mouse-up reaches this window even when released outside it;
            // otherwise the armed control's pressed state would be stuck.
            TakeNativeCapture();
            _pressCaptureHeld = true;
            SyncGestureState();
        }

        var focusBefore = FocusedControl;
        var (localX, localY) = ToLocal(target, windowX, windowY);

        _dispatchingMouseDown = true;
        _focusRedirectedDuringMouseDown = false;
        try
        {
            target.OnMouseDown(button, localX, localY);
        }
        finally
        {
            _dispatchingMouseDown = false;
        }

        // Set focus on click — not focus-visible (no ring). An already-focused target still goes
        // through SetFocus so a keyboard ring left by an earlier Tab is reconciled away. Skip it if
        // OnMouseDown redirected focus itself (a DataGrid opening an inline cell editor, or the
        // CodeDisplay find bar re-focusing its hit field) — including a redirect back onto the
        // already-focused control, which leaves FocusedControl == focusBefore and so is invisible to
        // that comparison; the _focusRedirectedDuringMouseDown flag records that SetFocus ran.
        // A target its own press disposed of takes no keys.
        bool takesFocus = target.Focusable && !target.IsDisposed;
        if (armsPress && takesFocus && FocusedControl == focusBefore && !_focusRedirectedDuringMouseDown)
            FocusByPress(target);
    }

    /// <summary>The focus a press gives the control under it. Also takes the keyboard back for the focused control.</summary>
    internal void FocusByPress(Control target)
    {
        bool wasFocused = FocusedControl == target;
        SetFocus(target, focusVisible: false);
        if (wasFocused)
            TakeKeyboardBack();
    }

    // Windows gives a window the keyboard back when it is clicked, but not one styled WS_EX_NOACTIVATE. Only for a press:
    // code also focuses the focused control again, as a picker does when its list closes because the user went elsewhere.
    private void TakeKeyboardBack()
    {
        if (_window.StaysInactive)
            _window.FocusOwnHandle(FocusedControl);
    }

    public void HandleMouseUp(MouseButton button, int windowX, int windowY)
    {
        if (_pointerSession is { } session)
        {
            if (_pointerSessionButton is { } armingButton && armingButton != button)
                return;
            session.PointerReleased(windowX, windowY);
            return;
        }

        var hit = HitTestEngine.HitTest(_window, windowX, windowY);
        var armed = _pressedControl;
        var target = _capturedControl ?? armed;
        // Not the button that armed the press: the press and its capture stay until that button comes up.
        if (armed is not null && _pressedButton != button)
        {
            var receiver = _capturedControl ?? armed;
            var (otherX, otherY) = ToLocal(receiver, windowX, windowY);
            receiver.DispatchMouseUp(button, otherX, otherY, landedOutside: hit != receiver);
            return;
        }
        // A hold taken by HoldGestureSync stays: a nested loop inside it (a drop handler's dialog) delivers whole clicks.
        var priorDeferred = _syncDeferred;
        _syncDeferred = true;

        try
        {
            // Release the implicit press capture before routing the up, so a handler that opens a
            // capture-holding popup (menu, popover) isn't immediately un-captured by us.
            if (armed is not null && _capturedControl is null)
                DropNativeCapture();

            if (armed is not null)
            {
                armed.IsPressed = false;
                _pressedControl = null;
                _pressCaptureHeld = false;
                _pressedButton = null;
            }

            if (target is null)
                return;

            var (localX, localY) = ToLocal(target, windowX, windowY);
            target.DispatchMouseUp(button, localX, localY, landedOutside: hit != target);

            if (button == MouseButton.Left && armed is not null && hit == armed)
                armed.OnClick();
        }
        finally
        {
            // After the gesture's own handlers, never before: a deferred zoom change applies here,
            // and it must not re-lay the tree out while the drag is still finishing.
            _syncDeferred = priorDeferred;
            SyncGestureState();
        }
    }

    /// <summary>
    /// Dispatch a Windows double-click (WM_*BUTTONDBLCLK) to the hit-test target, respecting
    /// capture. Windows still sends only one down for a double-click, so the window's WndProc
    /// fires a plain <see cref="HandleMouseDown"/> for the same message first, then this. FX-04.
    /// </summary>
    public void HandleMouseDoubleClick(MouseButton button, int windowX, int windowY)
    {
        var target = _capturedControl ?? HitTestEngine.HitTest(_window, windowX, windowY);
        if (target is null)
            return;

        var (localX, localY) = ToLocal(target, windowX, windowY);
        target.OnMouseDoubleClick(button, localX, localY);
    }

    public void HandleMouseLeave()
    {
        // Keep the armed reference so dragging back over the control re-presses it. A captured
        // drag keeps its press even outside the window — SetCapture keeps mouse-moves flowing.
        if (_pressedControl is not null && _capturedControl != _pressedControl)
            _pressedControl.IsPressed = false;

        LeaveHovered(null);
        _hoveredControl = null;
        UpdatePointerWithin(null);
    }

    // The controls marked IsPointerWithin: the hover target and its ancestors as they were when marked.
    // Kept rather than recomputed from the previous target, whose parent chain may have changed since.
    private HashSet<Control> _pointerWithin = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Move <see cref="Control.IsPointerWithin"/> onto <paramref name="target"/> and its ancestors. A
    /// control that stays on the chain hears nothing, so moving between two children of a panel never
    /// tells the panel the pointer left it.
    /// </summary>
    private void UpdatePointerWithin(Control? target)
    {
        var entering = new HashSet<Control>(ReferenceEqualityComparer.Instance);
        for (var control = target; control is not null; control = control.Parent)
            entering.Add(control);
        foreach (var control in _pointerWithin)
        {
            if (!entering.Contains(control))
                control.IsPointerWithin = false;
        }
        foreach (var control in entering)
            control.IsPointerWithin = true;
        _pointerWithin = entering;
    }

    /// <summary>Whether the latest input was a key rather than a click: focus the app moves on its behalf shows its ring (§6).</summary>
    internal bool LastInputWasKeyboard => _lastInputWasKeyboard;

    /// <summary>Records a key the window handles before it reaches <see cref="HandleKeyDown"/> (a preview chord).</summary>
    internal void MarkKeyboardInput() => _lastInputWasKeyboard = true;

    /// <summary>Returns <c>true</c> if some control in the focus chain consumed the key.</summary>
    public bool HandleKeyDown(int keyCode)
    {
        _lastInputWasKeyboard = true;

        // Ctrl and Shift change what a pointer session would do, and belong to it while it runs.
        if (_pointerSession is { } session && keyCode is VkControl or VkShift)
        {
            session.ModifiersChanged();
            return true;
        }

        // A recording control (a listening HotkeyInput) records Escape, Tab, Enter and the Apps key
        // instead of letting them dismiss overlays, move focus or open a context menu.
        if (FocusedControl is { YieldsPreviewChords: true } recorder)
            return recorder.OnKeyDown(keyCode);

        // VK_ESCAPE is checked ahead of Tab and the general bubble — see HandleEscape.
        if (keyCode == VkEscape)
            return HandleEscape(FocusedControl);

        // The Menu/Apps key opens the focused control's context menu at its own rect.
        if (keyCode == VirtualKeys.Apps && TryOpenContextMenuForFocused())
            return true;

        var navOverlay = _openOverlays.Count > 0 ? _openOverlays[^1] as IKeyboardNavigableOverlay : null;

        // Tab navigation — only plain Tab and Shift+Tab move focus.
        // Ctrl+Tab is forwarded to the focused control (e.g. TabControl uses it for tab cycling).
        if (keyCode == VirtualKeys.Tab)
        {
            // A menu open on top closes on Tab (it returns false); then the normal traversal below
            // advances focus onward exactly once (overlays.md: "Tab closes and moves focus onward").
            navOverlay?.HandleNavigationKey(VirtualKeys.Tab);

            bool ctrl = InputState.IsKeyDown(0x11); // VK_CONTROL
            bool shift = InputState.IsKeyDown(0x10); // VK_SHIFT
            KeepFocusPlace();
            if (HandleTabKey(ctrl, shift))
                return true;
            // Ctrl+Tab falls through to the normal bubble below (e.g. TabControl cycling).
        }
        // In-menu nav keys go to the topmost menu overlay first; an unconsumed Left/Right at a
        // menubar dropdown's root bubbles on (return false) so the focused Menu can hop neighbors.
        else if (navOverlay is not null && IsMenuNavigationKey(keyCode) && navOverlay.HandleNavigationKey(keyCode))
        {
            return true;
        }

        return keyCode == VirtualKeys.Return ? HandleEnter(FocusedControl) : BubbleKeyDown(FocusedControl, keyCode);
    }

    private static bool IsMenuNavigationKey(int keyCode) =>
        keyCode
            is VirtualKeys.Up
                or VirtualKeys.Down
                or VirtualKeys.Left
                or VirtualKeys.Right
                or VirtualKeys.Home
                or VirtualKeys.End
                or VirtualKeys.Return
                or VirtualKeys.Space;

    /// <summary>
    /// True when the topmost open overlay is an active menu keyboard target. The owner window's
    /// WM_KEYDOWN/WM_CHAR then skip their focused-TextBox EDIT-divert so an open menu (e.g. one
    /// opened with Shift+F10 over a focused field) receives arrows/type-ahead instead of the EDIT.
    /// </summary>
    internal bool TopmostOverlayIsMenu =>
        _openOverlays.Count > 0 && _openOverlays[^1] is IKeyboardNavigableOverlay { IsMenuKeyboardTarget: true };

    /// <summary>The newest open overlay on this window's Esc stack, or null when none is open.</summary>
    internal IDismissibleOverlay? TopmostOverlay => _openOverlays.Count > 0 ? _openOverlays[^1] : null;

    /// <summary>
    /// The single crossing point for VK_ESCAPE — reached both from <see cref="HandleKeyDown"/>'s own
    /// WM_KEYDOWN dispatch and from a native-EDIT host's forwarded Esc (<c>TextBox.HandleEscapeKey</c>,
    /// which calls this directly since OS keyboard focus sits on its offscreen EDIT, not on this
    /// router, so <see cref="HandleKeyDown"/> never sees the key at all). Checks this window's
    /// overlay stack before falling back to <see cref="BubbleKeyDown"/>, so an open overlay always
    /// wins the first Esc — including one hosted inside a Popover whose content has no
    /// <see cref="Control.Parent"/> chain back to this window, where bubbling alone would dead-end.
    /// Popped overlays are re-checked rather than assumed gone: a MenuPopup chain's deepest submenu
    /// closes on one press while the chain itself stays registered, so a second press reaches the
    /// SAME top-of-stack entry and this time closes the whole thing.
    /// </summary>
    internal bool HandleEscape(Control? bubbleStart)
    {
        // Reachable directly from native-EDIT subclass forwarding (TextBox.HandleEscapeKey),
        // which skips HandleKeyDown — still keyboard input.
        _lastInputWasKeyboard = true;

        // An in-progress keyboard activation owns Esc (Task 4.4): cancel the armed Space without
        // firing OnClick, and consume the key here — do NOT also let the same press dismiss an
        // overlay open underneath. Checked ahead of the overlay stack, which is otherwise unchanged.
        if (bubbleStart?.IsKeyActivationArmed == true)
        {
            bubbleStart.CancelKeyActivation();
            return true;
        }

        if (_openOverlays.Count > 0)
        {
            var top = _openOverlays[^1];
            var focusTarget = top.DismissForEscape();
            if (focusTarget is { Visible: true, Focusable: true } && focusTarget.OwnerWindow == _window)
                SetFocus(focusTarget, focusVisible: true);
            return true;
        }

        return BubbleDialogKey(bubbleStart, VkEscape);
    }

    /// <summary>
    /// The single crossing point for VK_RETURN — reached from <see cref="HandleKeyDown"/> and from a
    /// native-EDIT host's forwarded Enter (<c>TextBox.HandleEnterKey</c>), which skips
    /// <see cref="HandleKeyDown"/> because OS keyboard focus sits on its EDIT.
    /// </summary>
    internal bool HandleEnter(Control? bubbleStart)
    {
        // HandleKeyDown has already set this; a native EDIT's forwarded Enter has not.
        _lastInputWasKeyboard = true;
        return BubbleDialogKey(bubbleStart, VirtualKeys.Return);
    }

    /// <summary>
    /// <see cref="BubbleKeyDown"/> for the two keys a dialog acts on. It stops at the topmost focus
    /// scope, so a key nothing claims cannot act on what lies behind an open modal, and it starts at
    /// that scope when nothing inside it holds focus.
    /// </summary>
    private bool BubbleDialogKey(Control? start, int keyCode)
    {
        var scope = CurrentFocusScope;
        if (start is null || (!ReferenceEquals(scope, _window) && !IsWithinScope(start, scope) && IsWithinScope(start, _window)))
            start = scope;
        for (var c = start; c is not null; c = c.Parent)
        {
            if (c.OnKeyDown(keyCode))
                return true;
            if (ReferenceEquals(c, scope))
                return false;
        }
        return false;
    }

    /// <summary>
    /// Register an open overlay on this window's Esc-dismissal stack (most-recently-opened last).
    /// Idempotent per overlay — re-pushing one already on the stack (e.g. a Popover resuming from
    /// its leave animation) is a no-op so it keeps its existing stack position.
    /// </summary>
    internal void PushOverlay(IDismissibleOverlay overlay)
    {
        if (!_openOverlays.Contains(overlay))
            _openOverlays.Add(overlay);
    }

    /// <summary>Remove <paramref name="overlay"/> from the Esc-dismissal stack. A no-op if it isn't on it.</summary>
    internal void PopOverlay(IDismissibleOverlay overlay) => _openOverlays.Remove(overlay);

    /// <summary>The open overlays, most recently opened last.</summary>
    internal IReadOnlyList<IDismissibleOverlay> OpenOverlays => _openOverlays;

    /// <summary>
    /// Close every open overlay at once, newest first, and empty the Esc stack: the window is being destroyed, so
    /// nothing may wait for a leave animation. The stack is emptied before the walk, so an overlay that pops itself
    /// while closing finds nothing to pop. An overlay that throws is reported through
    /// <see cref="MessageLoop.HandleDispatchException"/> and the walk goes on.
    /// </summary>
    internal void CloseOverlaysNow()
    {
        var open = _openOverlays.ToArray();
        _openOverlays.Clear();
        for (int i = open.Length - 1; i >= 0; i--)
        {
            try
            {
                open[i].CloseNow();
            }
            catch (Exception ex)
            {
                // CloseNow runs consumer code (Popover raises Closed) inside WM_DESTROY, where an escaping exception
                // would skip the content-tree disposal and the last window's loop exit and leave the other popups open.
                MessageLoop.HandleDispatchException(ex);
            }
        }
    }

    /// <summary>
    /// Core Tab-key handling, isolated from live OS modifier state so tests can drive Shift+Tab
    /// deterministically (<see cref="NativeMethods.GetKeyState"/> reads the real keyboard and
    /// isn't settable from a test — mirrors why <c>TabKeyboardController</c> takes explicit
    /// ctrl/shift booleans). Returns <c>false</c> for Ctrl+Tab, which <see cref="HandleKeyDown"/>
    /// then falls through to the normal bubble (e.g. TabControl cycling); returns <c>true</c>
    /// otherwise — plain/Shift+Tab is always consumed by the router, even when the current focus
    /// scope (see <see cref="PushFocusScope"/>) has no focusable target, so an open, empty modal
    /// never leaks Tab through to whatever is behind it.
    /// </summary>
    internal bool HandleTabKey(bool ctrl, bool shift)
    {
        // Reachable directly from native-EDIT subclass forwarding (TextBox.HandleTabForward),
        // which skips HandleKeyDown — still keyboard input.
        _lastInputWasKeyboard = true;

        // A focused editor (e.g. CodeDisplay) can claim Tab to insert indentation, and Shift+Tab with it unless it
        // lets Shift+Tab move focus back (WantsShiftTabKey, which defaults to WantsTabKey).
        if (!ctrl && FocusedControl is { } focused && (shift ? focused.WantsShiftTabKey : focused.WantsTabKey))
        {
            focused.OnKeyDown(0x09); // VK_TAB
            return true;
        }
        if (ctrl)
            return false;

        MoveFocusInTabOrder(shift);
        return true;
    }

    /// <summary>
    /// The Tab traversal of <see cref="HandleTabKey"/> once the focused control has not claimed the key: focus
    /// the next (or, with <paramref name="reverse"/>, the previous) stop of the current focus scope with its
    /// ring, and return it. With no stop, returns null and changes nothing.
    /// </summary>
    internal Control? MoveFocusInTabOrder(bool reverse)
    {
        var next = FocusManager.GetNextFocusable(CurrentFocusScope, FocusedControl, reverse);
        if (next is null)
            return null;
        _lastInputWasKeyboard = true;
        SetFocus(next, focusVisible: true);
        return next;
    }

    /// <summary>
    /// Push a focus scope onto the stack. While it's on top, <see cref="HandleTabKey"/>'s Tab
    /// traversal is confined to <paramref name="scope"/>'s subtree, and the control focused right
    /// now is captured to restore when the scope pops (see <see cref="PopFocusScope"/>). Also
    /// moves focus to the scope's first focusable control in document order (root included) via
    /// <see cref="FocusManager.GetNextFocusable(Control,Control?,bool)"/> — a scope root is
    /// typically itself <see cref="Control.Focusable"/> (ModalDialog, Drawer), so it lands there,
    /// matching what those controls did by unconditionally focusing themselves on open. If the
    /// scope has no focusable control at all, focus is left where it is (Tab still won't escape —
    /// see <see cref="HandleTabKey"/>). Idempotent per control: pushing a scope that's already on
    /// the stack (an overlay re-opened before its close animation popped it) is a no-op, so the
    /// original restore target and stack position survive the interruption instead of being
    /// clobbered or duplicated.
    /// </summary>
    /// <param name="scope">The overlay root the Tab traversal is confined to.</param>
    /// <param name="initialFocus">
    /// Optional explicit initial-focus target (e.g. <c>AlertDialog</c>'s Cancel button — modals.md
    /// "initial focus lands on Cancel, so a reflexive Enter is safe"), overriding the default
    /// first-focusable-in-document-order search below. Null (every pre-existing caller) preserves
    /// the original behavior exactly.
    /// </param>
    public void PushFocusScope(Control scope, Control? initialFocus = null)
    {
        if (_focusScopes.Exists(e => e.Scope == scope))
            return;
        _focusScopes.Add((scope, FocusedControl, false));
        var initial = initialFocus ?? FocusManager.GetNextFocusable(scope, null, false);
        // Ring visibility follows the input that opened the scope (§6), as PopFocusScope's restore does:
        // a dialog opened with a key shows where its focus landed, one opened with the pointer does not.
        if (initial is not null)
            SetFocus(initial, focusVisible: _lastInputWasKeyboard);
    }

    /// <summary>
    /// Claim a focus scope for an overlay whose keyboard focus has ALREADY been placed, without
    /// moving focus. Used when the overlay's content redirected focus from inside its own
    /// <see cref="Control.OnMouseDown"/> — a <c>CodeDisplay</c> routing a click to its find bar, a
    /// <c>DataGrid</c> opening an inline editor. <see cref="PushFocusScope"/> is wrong there twice
    /// over: it would capture the restore target AFTER the redirect (recording the redirected-to
    /// control as the thing to restore to) and then move focus again, undoing the redirect. So the
    /// pre-click focus is passed in explicitly and focus is left exactly where the content put it.
    /// Idempotent per scope, like <see cref="PushFocusScope"/>.
    /// </summary>
    internal void PushFocusScopeForPlacedFocus(Control scope, Control? restore)
    {
        int idx = _focusScopes.FindIndex(e => e.Scope == scope);
        if (idx >= 0)
        {
            // Already claimed by an earlier click in the same overlay (a click in the editor body,
            // then one in its find field). Keep that click's restore target — it is the older, and
            // therefore correct, pre-overlay focus — but record that focus may now sit outside the
            // tree, or the close would strand it.
            var existing = _focusScopes[idx];
            _focusScopes[idx] = (existing.Scope, existing.Restore, true);
            return;
        }
        _focusScopes.Add((scope, restore, true));
    }

    /// <summary>
    /// Remove <paramref name="scope"/> from the focus-scope stack wherever it sits — NOT a blind
    /// pop. Overlays can close out of order (e.g. a background modal dismissed programmatically
    /// while a nested one is still open); a blind pop would remove whatever is on top instead of
    /// the scope that's actually closing and corrupt traversal for the overlay still open. A
    /// no-op if <paramref name="scope"/> isn't on the stack. Only restores focus when the popped
    /// scope WAS the top one — a non-top close leaves the live focus state (owned by whichever
    /// scope is still on top) alone — and only when focus still belongs to the closing scope, so a
    /// caller that already moved focus elsewhere (e.g. app code) isn't overridden.
    /// </summary>
    public void PopFocusScope(Control scope)
    {
        int idx = _focusScopes.FindIndex(e => e.Scope == scope);
        if (idx < 0)
            return;
        bool wasTop = idx == _focusScopes.Count - 1;
        var (_, restore, hostsDetachedFocus) = _focusScopes[idx];
        _focusScopes.RemoveAt(idx);

        if (!wasTop || FocusedControl is null)
            return;

        // "Still owned by the closing scope" is normally "structurally inside it". A scope that
        // placed focus on content living OUTSIDE the Parent tree (CodeDisplay's find bar, a DataGrid
        // inline editor) also owns focus left on a control that chains to no window at all — that is
        // stranded, not deliberate. The HostsDetachedFocus flag keeps this narrow: without it, an
        // ordinary scope would steal focus back from any control app code focused before it could be
        // parented.
        bool ownsFocus = IsWithinScope(FocusedControl, scope) || (hostsDetachedFocus && !IsWithinScope(FocusedControl, _window));
        if (!ownsFocus)
            return;

        // Ring visibility follows the modality of whatever input closed the scope (§6): a
        // keyboard-driven close (Esc, Enter-commit) restores the trigger WITH its ring, exactly
        // like HandleEscape's overlay-stack path; a pointer-driven close restores ring-less.
        RestoreFocus(IfFocusable(restore), focusVisible: _lastInputWasKeyboard);
    }

    /// <summary>True while a control handles the press on it (<see cref="Control.OnMouseDown"/>).</summary>
    internal bool IsDispatchingPress => _dispatchingMouseDown;

    /// <summary>
    /// True while the focus goes back to where it was before a popup, dialog or menu mode took it, or moves on because its
    /// control went away. That is no request for the keyboard: both also happen while the user is in another program.
    /// </summary>
    internal bool IsRestoringFocus { get; private set; }

    /// <summary><see cref="SetFocus"/> for a control that did not ask for the focus (<see cref="IsRestoringFocus"/>).</summary>
    internal void RestoreFocus(Control? control, bool focusVisible)
    {
        bool prior = IsRestoringFocus;
        IsRestoringFocus = true;
        try
        {
            SetFocus(control, focusVisible);
        }
        finally
        {
            IsRestoringFocus = prior;
        }
    }

    private Control? IfFocusable(Control? restore) =>
        restore is { Visible: true, Focusable: true } && restore.OwnerWindow == _window ? restore : null;

    /// <summary>The topmost pushed focus scope, or the whole window when none is active.</summary>
    private Control CurrentFocusScope => _focusScopes.Count > 0 ? _focusScopes[^1].Scope : _window;

    /// <summary>
    /// The topmost pushed focus scope's owner, or <c>null</c> when none is active. <see cref="PushFocusScope"/>
    /// adds its entry before it moves focus into the scope, so a control's own <see cref="Control.OnLostFocus"/>
    /// can read this to tell a redirect INTO a scope it owns (e.g. a DataGrid combo/date popover taking the
    /// click that opened it) apart from a genuine external focus change.
    /// </summary>
    internal Control? TopFocusScopeOwner => _focusScopes.Count > 0 ? _focusScopes[^1].Scope : null;

    /// <summary>
    /// True while any pushed focus scope is a window-level overlay. A popover opened from inside a dialog sits
    /// above the dialog's scope, so the whole stack is read rather than its top.
    /// </summary>
    internal bool HasModalOverlay => _focusScopes.Exists(e => e.Scope.IsTopmostOverlay);

    private static bool IsWithinScope(Control control, Control scope)
    {
        for (Control? c = control; c is not null; c = c.Parent)
            if (c == scope)
                return true;
        return false;
    }

    /// <summary>
    /// Walk from <paramref name="start"/> up through <see cref="Control.Parent"/> ancestors, calling
    /// <see cref="Control.OnKeyDown"/> on each until one returns <c>true</c> (stop) or the root is
    /// passed. <see cref="HandleKeyDown"/> uses this starting at <see cref="FocusedControl"/>; a
    /// native-EDIT host (TextBox/Textarea) also calls it directly, starting at itself, when its
    /// subclassed EDIT sees a key the router's WM_KEYDOWN dispatch never reaches — OS keyboard
    /// focus sits on the EDIT there, so the caller names its start explicitly rather than relying
    /// on this router having been told about the move.
    /// <para>
    /// A start inside a Popover terminates at the popover, which is a detached root with no
    /// <see cref="Control.Parent"/>: an unconsumed key never leaks into the window tree behind
    /// the popup.
    /// </para>
    /// </summary>
    internal static bool BubbleKeyDown(Control? start, int keyCode)
    {
        for (var c = start; c is not null; c = c.Parent)
            if (c.OnKeyDown(keyCode))
                return true;
        return false;
    }

    public void HandleKeyUp(int keyCode)
    {
        if (_pointerSession is { } session && keyCode is VkControl or VkShift)
        {
            session.ModifiersChanged();
            return;
        }

        FocusedControl?.OnKeyUp(keyCode);
    }

    public void HandleChar(char c)
    {
        // A recording control takes characters ahead of any overlay, as it takes key-downs in HandleKeyDown.
        if (FocusedControl is { YieldsPreviewChords: true } recorder)
        {
            recorder.OnChar(c);
            return;
        }

        // Type-ahead: an open menu overlay gets the character first; only an unconsumed char
        // falls through to the focused control (a form field inside a plain popover keeps typing).
        if (_openOverlays.Count > 0 && _openOverlays[^1] is IKeyboardNavigableOverlay nav && nav.HandleNavigationChar(c))
            return;
        FocusedControl?.OnChar(c);
    }

    // ── Menu-family entry seams (Task 4.5c, ON-7) ──

    private bool _altArmed;

    internal bool IsAltArmedForTest => _altArmed;

    /// <summary>
    /// A system key-down from the window, or from a focused TextBox's EDIT. Alt only arms and waits for its
    /// release, so an Alt+key chord and AltGr (Ctrl+Alt) never enter menubar focus and a held Alt does nothing
    /// until it is released; F10 toggles at once. Returns true when consumed, so DefWindowProc does not open the system menu.
    /// </summary>
    internal bool HandleSystemKeyDown(int keyCode, bool isRepeat, bool ctrlHeld)
    {
        // Alt during a pointer session is a modifier for it; it must not also arm the menu bar.
        if (_pointerSession is { } session && keyCode == VirtualKeys.Alt)
        {
            session.ModifiersChanged();
            return true;
        }

        if (keyCode != VirtualKeys.Alt)
            DisarmAlt();

        if (keyCode == VirtualKeys.F10)
            return isRepeat ? FindMenu(_window) is not null : ToggleMenuBar();

        if (keyCode != VirtualKeys.Alt || FindMenu(_window) is null)
            return false;

        if (!isRepeat && !ctrlHeld)
            _altArmed = true;
        return true;
    }

    /// <summary>An Alt release toggles menubar focus only when its own press armed and nothing came between.</summary>
    internal bool HandleSystemKeyUp(int keyCode)
    {
        if (_pointerSession is { } session && keyCode == VirtualKeys.Alt)
        {
            session.ModifiersChanged();
            return true;
        }

        if (keyCode != VirtualKeys.Alt || !_altArmed)
            return false;
        _altArmed = false;
        return ToggleMenuBar();
    }

    internal void DisarmAlt() => _altArmed = false;

    private bool ToggleMenuBar()
    {
        var menu = _menuBarActive ?? FindMenu(_window);
        if (menu is null)
            return false;

        _lastInputWasKeyboard = true;

        // Windows' own convention: the menu key closes an open dropdown instead of toggling past it.
        if (menu.IsDropdownOpen)
        {
            menu.CloseDropdown();
            if (_menuBarActive is not null)
                ExitMenuBar();
            return true;
        }

        if (_menuBarActive is not null)
        {
            ExitMenuBar();
            return true;
        }

        if (HasModalOverlay)
            return true;

        EnterMenuBar(menu);
        return true;
    }

    private Menu? _menuBarActive;
    private Control? _menuBarRestore;

    // Menu mode a click entered rather than Alt/F10; true only while _menuBarActive is set.
    private bool _menuBarByClick;

    private void EnterMenuBar(Menu menu)
    {
        _menuBarActive = menu;
        _menuBarRestore = FocusedControl;
        menu.BeginKeyboardFocus();
        SetFocus(menu, focusVisible: true);
    }

    /// <summary>
    /// A click is opening a dropdown of <paramref name="menu"/>. The click focuses the bar, so arrows can hop between
    /// its titles, but only for as long as menu mode lasts: the control focused before the click is restored when the
    /// menu is left, as after Alt/F10 (navigation.md MenuBar). A bar already in menu mode or already focused keeps
    /// its state.
    /// </summary>
    internal void EnterMenuBarByClick(Menu menu)
    {
        if (_menuBarActive is not null || FocusedControl == menu)
            return;
        _menuBarActive = menu;
        _menuBarRestore = FocusedControl;
        _menuBarByClick = true;
    }

    /// <summary>
    /// Focus left a bar a click put in menu mode: menu mode ends where focus went, so a later Alt enters the bar
    /// afresh instead of restoring a stale control.
    /// </summary>
    internal void LeaveMenuBarByClick(Menu menu)
    {
        if (!_menuBarByClick || _menuBarActive != menu)
            return;
        _menuBarActive = null;
        _menuBarRestore = null;
        _menuBarByClick = false;
    }

    /// <summary>A click on the menubar ran a command without opening a menu: focus stays where it was.</summary>
    internal void KeepFocusOnClick()
    {
        if (_dispatchingMouseDown)
            _focusRedirectedDuringMouseDown = true;
    }

    /// <summary>Leave menubar keyboard focus and restore the control focused before entry. Invoked by the
    /// Alt/F10 toggle (<see cref="ToggleMenuBar"/>), by <see cref="Menu.OnKeyDown"/> on Esc while no
    /// dropdown is open, and by the menu when a dropdown is dismissed any way other than Esc, or by Esc in a menu a
    /// click opened (<see cref="MenuPopup"/>'s DismissForEscape). Focus a
    /// click took into the bar comes back with its ring only when a key ended menu mode (§6).</summary>
    internal void ExitMenuBar()
    {
        var menu = _menuBarActive;
        bool byClick = _menuBarByClick;
        _menuBarActive = null;
        _menuBarByClick = false;
        menu?.EndKeyboardFocus();
        var restore = _menuBarRestore;
        _menuBarRestore = null;
        RestoreFocus(IfFocusable(restore), focusVisible: !byClick || _lastInputWasKeyboard);
    }

    /// <summary>Depth-first search for the first <see cref="Menu"/> in the window's visual tree
    /// (a plain type check — NativeAOT-safe, no reflection).</summary>
    private static Menu? FindMenu(Control root)
    {
        if (root is Menu m)
            return m;
        if (root is ContainerControl container)
            foreach (var child in container.Children)
                if (FindMenu(child) is { } found)
                    return found;
        return null;
    }

    /// <summary>
    /// Open the focused control's <see cref="Control.ContextMenu"/>, if any, anchored to that control
    /// (BottomStart) with its first enabled row highlighted. Used by Shift+F10 (via
    /// <see cref="HandleShiftF10"/>) and the Menu/Apps key. Returns <c>false</c> when the focused
    /// control has no context menu.
    /// </summary>
    internal bool TryOpenContextMenuForFocused()
    {
        if (FocusedControl is not { ContextMenu: { } menu } control)
            return false;
        menu.ShowAtControl(control);
        return true;
    }

    /// <summary>Shift+F10 arrives on WM_SYSKEYDOWN (F10 is a system key). The window routes it here so
    /// it opens the focused control's context menu just like the Apps key does.</summary>
    internal bool HandleShiftF10() => TryOpenContextMenuForFocused();

    /// <summary>True while Alt/F10 menubar keyboard focus is active (drives Esc-exit vs. Esc-bubble).</summary>
    internal bool IsMenuBarActive => _menuBarActive is not null;

    /// <summary>True while the menu mode in force was entered by a click on a bar that did not have focus.</summary>
    internal bool IsMenuBarActiveByClick => _menuBarActive is not null && _menuBarByClick;

    public void SetFocus(Control? control, bool focusVisible = false)
    {
        focusVisible |= _dispatchingKeyPointer;
        // Record redirects made from inside an OnMouseDown dispatch (see HandleMouseDown): a same-control
        // refocus can't be seen by comparing FocusedControl before/after, so the click-focus guard reads
        // this flag instead of only that comparison.
        if (_dispatchingMouseDown)
            _focusRedirectedDuringMouseDown = true;

        if (FocusedControl == control)
        {
            // A same-control refocus still reconciles the ring (§6: mouse focus shows no ring,
            // keyboard focus does): clicking an already-keyboard-focused control arrives here
            // with focusVisible: false and must drop the stale ring instead of early-returning
            // past it; a Tab that lands back on the only focusable re-shows it.
            if (control is not null)
                control.IsFocusVisible = focusVisible;
            if (_dispatchingMouseDown)
                TakeKeyboardBack();
            return;
        }

        if (FocusedControl is not null)
        {
            // An armed Space activation (Task 4.4) must not survive focus leaving its control:
            // otherwise the outgoing control stays visually pressed and a later key-up — or a
            // refocus-and-Space — fires a spurious OnClick. CancelKeyActivation is idempotent, so
            // the guard just keeps the common (nothing-armed) focus change a no-op.
            if (FocusedControl.IsKeyActivationArmed)
                FocusedControl.CancelKeyActivation();
            FocusedControl.IsFocused = false;
            FocusedControl.IsFocusVisible = false;
            FocusedControl.OnLostFocus();
        }

        _window.ResetNativeInput();
        FocusedControl = control;
        NoteFocusPlace(control);

        // Pull OS keyboard focus to the main window so visual-node controls (which have no
        // HWND of their own) receive WM_CHAR/WM_KEYDOWN. A native-input control (TextBox)
        // re-grabs OS focus for its EDIT in OnGotFocus below. Without this, focus moving from
        // a TextBox's EDIT to a visual-node editor would leave the EDIT with OS keyboard focus,
        // making the visual-node editor appear read-only.
        _window.FocusOwnHandle(control);

        if (control is not null)
        {
            control.IsFocused = true;
            control.IsFocusVisible = focusVisible;
            control.OnGotFocus();
            Automation.Providers.AutomationEvents.FocusChanged(control);
            // Keyboard focus may land on a control scrolled out of view; a click can only land on one in view.
            if (focusVisible)
                for (var ancestor = control.Parent; ancestor is not null; ancestor = ancestor.Parent)
                    if (ancestor is ScrollViewer viewer)
                        viewer.ScrollIntoView(control);
        }
    }

    /// <summary>Convert window coordinates to control-local coordinates.</summary>
    private static (int X, int Y) ToLocal(Control control, int windowX, int windowY)
    {
        var (x, y) = CoordinateMapper.FromWindow(control, windowX, windowY);
        return ((int)x, (int)y);
    }
}
