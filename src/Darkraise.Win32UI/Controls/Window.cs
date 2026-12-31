namespace Darkraise.Win32UI.Controls;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public partial class Window : ContainerControl
{
    private const int CW_USEDEFAULT = unchecked((int)0x80000000);

    /// <summary>The window background is the page surface — the root of the §3.1 raise ladder.</summary>
    protected internal override SurfaceLevel? ProvidedSurface => SurfaceLevel.Base;

    // ── Application lifetime (UI-thread state, like all window bookkeeping) ──
    private static readonly List<Window> _openWindows = [];

    // Every shown window, dialogs included. _openWindows is the APPLICATION-LIFETIME registry and
    // deliberately drops anything with ParticipatesInShutdown false, so it cannot answer "which
    // windows are on screen" — which is the question a process-wide scale change asks.
    private static readonly List<Window> _liveWindows = [];

    /// <summary>Every window currently shown, in the order they were shown.</summary>
    internal static IReadOnlyList<Window> LiveWindows => _liveWindows;

    /// <summary>When the application exits in response to windows closing.</summary>
    public static ShutdownMode ShutdownMode { get; set; } = ShutdownMode.OnLastWindowClose;

    /// <summary>
    /// The application's main window. Defaults to the first window shown; drives
    /// <see cref="ShutdownMode.OnMainWindowClose"/>.
    /// </summary>
    public static Window? MainWindow
    {
        get => Volatile.Read(ref _mainWindow);
        set => Volatile.Write(ref _mainWindow, value);
    }

    private static Window? _mainWindow;

    /// <summary>Number of open windows participating in application lifetime.</summary>
    public static int OpenWindowCount => _openWindows.Count;

    /// <summary>
    /// Whether this window counts toward application lifetime. Modal dialogs and other
    /// transient owned windows override this to false so closing them never exits the app.
    /// </summary>
    internal virtual bool ParticipatesInShutdown => true;

    internal void RegisterShown()
    {
        if (!ParticipatesInShutdown || _openWindows.Contains(this))
            return;
        _openWindows.Add(this);
        Interlocked.CompareExchange(ref _mainWindow, this, null);
    }

    internal void RegisterLive()
    {
        // Guarded like RegisterShown: Show() can re-enter on a window that already has a handle.
        if (!_liveWindows.Contains(this))
            _liveWindows.Add(this);
    }

    internal void UnregisterLive() => _liveWindows.Remove(this);

    /// <summary>
    /// Removes a destroyed window from the registry and reports whether the application
    /// should exit under the active <see cref="ShutdownMode"/>.
    /// </summary>
    internal static bool NotifyWindowDestroyed(Window window)
    {
        if (!_openWindows.Remove(window))
            return false;
        var wasMain = ReferenceEquals(Interlocked.CompareExchange(ref _mainWindow, null, window), window);
        return ShouldExitAfterClose(ShutdownMode, wasMain, _openWindows.Count);
    }

    internal static bool ShouldExitAfterClose(ShutdownMode mode, bool wasMainWindow, int remainingWindows) =>
        mode switch
        {
            ShutdownMode.OnLastWindowClose => remainingWindows == 0,
            ShutdownMode.OnMainWindowClose => wasMainWindow,
            _ => false,
        };

    // ── Retained-mode rendering ──
    private InputRouter? _inputRouter;
    private D2DRenderTargetManager? _d2dManager;
    private Direct2DDrawingContext? _d2dContext;

    // Maps native child HWNDs (e.g., EDIT inside TextBox) → owning Control
    // so Window can route WM_CTLCOLOREDIT, WM_COMMAND, etc. back to the owner.
    private readonly Dictionary<IntPtr, Control> _nativeChildOwners = [];

    private WindowChrome _chrome = new();
    private WindowTitleBar? _titleBar;

    private const uint WM_GETOBJECT = 0x003D;

    // Created on the first UI Automation request, so a window no client ever reads never loads UIAutomationCore.
    private WindowElementProvider? _automationRoot;

    internal WindowElementProvider? AutomationRootForTest => _automationRoot;

    internal WindowElementProvider AutomationRoot => _automationRoot ??= new WindowElementProvider(this);

    /// <summary>The root provider, or null when no client has asked this window for one.</summary>
    internal WindowElementProvider? ExistingAutomationRoot => _automationRoot;
    private string _title = "";
    private bool _isActive = true;

    private int _pushedCornerPreference;
    private int _cornerPreferencePushCount;

    private IntPtr _appIconBig;
    private IntPtr _appIconSmall;

    internal IntPtr AppIconBigHandle => _appIconBig;
    internal IntPtr AppIconSmallHandle => _appIconSmall;

    /// <summary>
    /// The drop target's managed object and its COM pointer, held together. The CCW itself keeps
    /// <c>_dropTarget</c> alive for as long as the native refcount behind <c>_dropTargetPtr</c> is
    /// non-zero, so this pairing isn't a lifetime requirement — it's what lets <c>_dropTarget</c>
    /// double as the "is a target registered" guard in EnableFileDrop and the <see
    /// cref="HasFileDropForTest"/> seam. Both DisableFileDrop and TeardownWindowResources clear them
    /// through <see cref="RevokeFileDropCore"/>, so a destroyed window leaves nothing registered.
    /// </summary>
    private OleDropTarget? _dropTarget;
    private IntPtr _dropTargetPtr;

    /// <summary>
    /// Test-only: whether a drop target is currently registered. There is no public reason to ask.
    /// </summary>
    internal bool HasFileDropForTest => _dropTarget is not null;

    // True while the window is disabled (e.g. blocked by a modal WindowDialog over it).
    // Drives a dim scrim painted over the whole window so it reads as inactive.
    private bool _disabledDimmed;

    // Matches ModalDialog/Drawer's own default BackdropBlur radius, keeping the cross-window
    // effect visually consistent with the same-window blur those controls paint themselves.
    private const float DisabledBackdropBlurAmount = 8f;

    // Test-only override for IsMinimized: null defers to the real IsIconic(Handle) read; set,
    // it wins outright. A bare Window in tests never has a live HWND (Handle stays Zero), so
    // IsMinimized is otherwise permanently false — this is the only way to exercise the
    // minimised-skip branch of the disabled-backdrop-blur gate without a real window.
    private bool? _minimizedOverrideForTest;

    // Sentinels no real WM_MOVE / WM_SIZE payload can produce, so the first message of each kind
    // always publishes rather than being swallowed as a duplicate of an assumed origin.
    private int _lastMovedX = int.MinValue,
        _lastMovedY = int.MinValue;
    private int _lastResizedWidth = -1,
        _lastResizedHeight = -1;

    private bool _trackingNcMouse;
    private bool _trackingMouse;
    private int _pressedNcButton = NativeConstants.HTNOWHERE;
    private CharSwallowLatch _charSwallow;
    private CharSwallowLatch _sysCharSwallow;
    private bool _keyDivertedToEdit;

    // Per-monitor-V2 DPI times app zoom: the visual tree, layout, and input all run in logical units
    // (1 unit == 1 px at 96 DPI and zoom 1.0). The render target maps logical to physical via its DPI,
    // and these helpers convert at the window boundary (client rect, mouse, native children).
    private float _monitorScale = 1f;
    private float _appliedZoom = 1f;
    private float _dpiScale = 1f;

    /// <summary>UI scale of this window: <see cref="MonitorScale"/> times the zoom it applied
    /// (1.0 at 96 DPI and zoom 1.0, 1.5 at 144 DPI, 1.8 at 144 DPI and zoom 1.2, ...).</summary>
    public float DpiScale => _dpiScale;

    /// <summary>DPI scale of the monitor alone (1.0 at 96 DPI). Frame metrics, the resize border and a plain
    /// window's outer size use this; content never does.</summary>
    public float MonitorScale => _monitorScale;

    /// <summary>The <see cref="UiZoom.Factor"/> this window laid out with.</summary>
    internal float AppliedZoom => _appliedZoom;

    private void UpdateDpiScale() => AdoptScales(DpiUtil.MonitorScaleFor(Handle), UiZoom.Factor);

    private void AdoptScales(float monitorScale, float zoom)
    {
        _monitorScale = monitorScale;
        _appliedZoom = zoom;
        _dpiScale = monitorScale * zoom;
    }

    internal void SetScalesForTest(float monitorScale, float zoom) => AdoptScales(monitorScale, zoom);

    private readonly ZoomChangeGate _zoomGate = new();

    internal ZoomChangeGate ZoomGateForTest => _zoomGate;

    /// <summary>The app zoom changed. Apply it now, or hold it until this window is free.</summary>
    internal void RequestZoom(float factor)
    {
        _zoomGate.Request(factor);
        ApplyPendingZoom();
    }

    /// <summary>Apply a held zoom change if nothing blocks it any more.</summary>
    internal void ApplyPendingZoom()
    {
        if (_zoomGate.TryTake(out float factor))
            ApplyZoom(factor);
    }

    /// <summary>The router tells the window when a mouse gesture starts and ends, so a zoom change
    /// arriving mid-drag waits for the drag rather than re-laying the tree out under it.</summary>
    internal void NotifyGestureStateChanged(bool inProgress)
    {
        _zoomGate.IsGesturing = inProgress;
        if (!inProgress)
            ApplyPendingZoom();
    }

    private void ApplyZoom(float factor)
    {
        if (factor == _appliedZoom)
            return;

        // The same order WM_DPICHANGED uses: adopt the scale, re-DPI the render target, then lay out
        // and repaint. The tree hears the new scale before anything re-lays out under it — including
        // ResizeForZoom, whose SetWindowPos sends a synchronous WM_SIZE that runs FillChildren — so a
        // control anchoring itself across the reflow still sees its old layout when it records.
        AdoptScales(_monitorScale, factor);
        _d2dManager?.ApplyScale();
        ContainerControl.RefreshScaleTree(this);
        ResizeForZoom();
        FillChildren();
        InvalidateVisual();
        // The pointer has not moved but what is under it has.
        _inputRouter?.RefreshHoverAtCursor();
    }

    /// <summary>A window whose outer size is derived from its content resizes here. A plain window
    /// keeps its physical bounds and lets the layout reflow into the new logical client area.</summary>
    private protected virtual void ResizeForZoom() { }

    /// <summary>A monitor change: the monitor scale moves, the applied zoom stays.</summary>
    internal void AdoptMonitorDpi(uint dpi) => AdoptScales(dpi == 0 ? 1f : dpi / 96f, _appliedZoom);

    /// <summary>True for a window whose size is measured from its content (a dialog), so its outer size and
    /// minimum grow with zoom. A plain window's authored size is a desktop size and ignores zoom.</summary>
    internal virtual bool SizeIsContentDerived => false;

    /// <summary>The scale that turns <see cref="Control.Width"/>/<see cref="Control.MinWidth"/> into physical
    /// window pixels.</summary>
    internal float SizeScale => SizeIsContentDerived ? _dpiScale : _monitorScale;

    /// <summary>UI scale layout must anticipate before the HWND exists: the <see cref="LayoutDpi"/> monitor
    /// times the current zoom; the window's own UI scale once it exists.</summary>
    internal float LayoutUiScale => Handle != IntPtr.Zero ? _dpiScale : LayoutDpi / 96f * UiZoom.Factor;

    /// <summary>The resize border belongs to the Windows frame, so it is sized at the monitor scale.</summary>
    internal static int ResizeBorderPhysical(int thicknessLogical, float monitorScale) =>
        Math.Max(1, DpiUtil.ToPhysical(thicknessLogical, monitorScale));

    /// <summary>Setting Width/Height/X/Y on a shown window is a desktop resize, so it follows the same rule
    /// as <see cref="Show"/>.</summary>
    internal override float BoundsScale => SizeScale;

    internal int ToLogical(int physical) => DpiUtil.ToLogical(physical, _dpiScale);

    // The scale this window renders and captures at. The live window DPI times the global zoom can differ from it: a
    // zoom held back mid-drag, or a simulated WM_DPICHANGED that leaves the real DPI behind.
    private protected override float ClientScale => _dpiScale;

    internal int ToPhysical(int logical) => DpiUtil.ToPhysical(logical, _dpiScale);

    // Caret blink: one shared timer per window drives every focused TextBox so
    // all carets in the window blink in unison (matching native OS behaviour) and
    // only the blinking controls invalidate, not the entire window.
    private const int CaretBlinkTimerId = 0x4244; // 'DB' — Darkraise Blink
    private readonly HashSet<Control> _caretBlinkers = [];
    private bool _caretBlinkVisible = true;

    /// <summary>Register a native child HWND for message routing to its owning control.</summary>
    internal void RegisterNativeChild(IntPtr childHwnd, Control owner) => _nativeChildOwners[childHwnd] = owner;

    internal bool HasNativeChildForTest(IntPtr childHwnd) => _nativeChildOwners.ContainsKey(childHwnd);

    /// <summary>Test seam: put a control in the blink set without a real window handle.
    /// <see cref="RegisterCaretBlinker"/> refuses to when there is none, because it also starts the
    /// timer — so a headless suite cannot observe the removal it is the point of.</summary>
    internal void AddCaretBlinkerForTest(Control control) => _caretBlinkers.Add(control);

    internal bool HasCaretBlinkerForTest(Control control) => _caretBlinkers.Contains(control);

    /// <summary>Unregister a native child HWND.</summary>
    internal void UnregisterNativeChild(IntPtr childHwnd) => _nativeChildOwners.Remove(childHwnd);

    /// <summary>
    /// Programmatically move keyboard focus to the given control. Pass
    /// <c>null</c> to clear focus. Modal controls (Dialog, Drawer) call
    /// this on open so Escape and arrow keys flow to them.
    /// </summary>
    public void SetFocus(Control? control, bool focusVisible = false)
    {
        _inputRouter?.SetFocus(control, focusVisible);
    }

    /// <summary>Current shared caret-blink visibility for this window. Flipped on each blink tick.</summary>
    internal bool CaretBlinkVisible => _caretBlinkVisible;

    /// <summary>Subscribe a control to the shared blink tick. Starts the timer on the first subscriber.</summary>
    internal void RegisterCaretBlinker(Control control)
    {
        if (Handle == IntPtr.Zero || !_caretBlinkers.Add(control))
            return;
        if (_caretBlinkers.Count == 1)
        {
            _caretBlinkVisible = true;
            // GetCaretBlinkTime returns ms; fall back to 530 (Windows default) when -1 (no blink).
            uint interval = NativeMethods.GetCaretBlinkTime();
            if (interval == 0 || interval == 0xFFFFFFFF)
                interval = 530;
            NativeMethods.SetTimer(Handle, (IntPtr)CaretBlinkTimerId, interval, IntPtr.Zero);
        }
        control.Invalidate();
    }

    /// <summary>Unsubscribe a control. Kills the timer when the last subscriber leaves.</summary>
    internal void UnregisterCaretBlinker(Control control)
    {
        if (!_caretBlinkers.Remove(control))
            return;
        if (_caretBlinkers.Count == 0 && Handle != IntPtr.Zero)
            NativeMethods.KillTimer(Handle, (IntPtr)CaretBlinkTimerId);
        control.Invalidate();
    }

    // ── Public configuration ──

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value)
                return;
            _title = value ?? "";
            if (Handle != IntPtr.Zero)
                NativeMethods.SendMessage(Handle, NativeConstants.WM_SETTEXT, IntPtr.Zero, _title);
        }
    }

    // The resize floor (WM_GETMINMAXINFO's ptMinTrackSize) reads the base Control.MinWidth/MinHeight —
    // a top-level window is never parent-measured, so the measure-clamp semantics never compete here.

    /// <summary>
    /// HWND that owns this window — passed as <c>hWndParent</c> at creation so the
    /// window floats above the owner, gets no separate taskbar button, and is
    /// destroyed with it. Default <see cref="IntPtr.Zero"/> = a top-level un-owned
    /// window (the app shell's behavior). Set before <see cref="Show"/>.
    /// </summary>
    internal IntPtr OwnerHandle { get; set; } = IntPtr.Zero;

    /// <summary>
    /// Invoked when this window, while disabled by a modal (its owner is blocked), detects a
    /// blocked interaction — the user clicked it, which the OS surfaces as a <c>WM_NCACTIVATE</c>
    /// activation attempt. A modal <c>WindowDialog</c> wires this to flash itself for attention;
    /// <c>null</c> whenever this window is not a modal-blocked owner.
    /// </summary>
    internal Action? BlockedInteractionHandler { get; set; }

    /// <summary>
    /// The modal dialog that disabled this window, set and cleared with <see cref="BlockedInteractionHandler"/>;
    /// <see cref="ModalForwarding"/> follows these links to the dialog that receives this window's activation.
    /// </summary>
    internal WindowDialog? BlockingDialog { get; set; }

    // Posted, not handled inline: activating the dialog inside WM_ACTIVATE or WM_SIZE would let the default
    // processing that follows pull activation back to this window.
    private const uint WM_FORWARD_ACTIVATION = NativeConstants.WM_APP + 0x200;

    /// <summary>
    /// The window chrome configuration — border, shadow, caption colors,
    /// system-button styles, corner radius, resize-grip thickness.
    /// Replace it with a different instance and call <see cref="RefreshChrome"/>
    /// to repaint, or mutate the existing instance's fields in place.
    /// </summary>
    public WindowChrome Chrome
    {
        get => _chrome;
        set
        {
            _chrome = value ?? new WindowChrome();
            RefreshChrome();
        }
    }

    /// <summary>
    /// Fires for every WM_KEYDOWN before the key is routed to the focused control.
    /// Return true to mark the key handled (it won't reach the control). Use for
    /// app-global shortcuts like Ctrl+Shift+P.
    /// </summary>
    public event Func<KeyChord, bool>? PreviewKeyDown;

    /// <summary>
    /// The application's own key preview, consulted by EVERY window — including the internal hosts
    /// behind the themed dialogs, which an app never constructs itself — before that window's own
    /// <see cref="PreviewKeyDown"/>. Returning true swallows the key exactly as the instance event
    /// does.
    /// <para>
    /// A single-owner property rather than an event, deliberately: <see cref="PreviewKeyDown"/> is
    /// multicast and only the LAST subscriber's return value gates the swallow, so a second
    /// subscriber silently disarms the ones before it. An app-wide chord must not depend on
    /// subscription order.
    /// </para>
    /// </summary>
    public static Func<KeyChord, bool>? AppPreviewKeyDown { get; set; }

    /// <summary>App zoom first, then the app hook, then this window's own. True means the key was claimed
    /// and the caller must swallow it. Zoom sits ahead of <see cref="AppPreviewKeyDown"/> rather than in
    /// it, because that hook is single-owner and an app that turns zoom on keeps it.</summary>
    internal bool DispatchPreviewChord(KeyChord chord) =>
        AppZoom.HandleChord(chord) || AppPreviewKeyDown?.Invoke(chord) == true || PreviewKeyDown?.Invoke(chord) == true;

    /// <summary>
    /// Offers a WM_KEYDOWN to the preview hooks as a chord with the live modifiers. True means the key was
    /// claimed: the caller swallows it, and this keystroke's WM_CHAR — which TranslateMessage queued before the
    /// keydown arrived — is armed for <see cref="SwallowChar"/>, or an unmodified printable hotkey ('/') types
    /// into the input it just focused. Both the window and a TextBox's native EDIT call this, one per keystroke.
    /// </summary>
    internal bool DispatchKeyDownChord(int keyCode)
    {
        // A new keystroke supersedes any pending char suppression from a previously swallowed key that
        // produced no WM_CHAR (e.g. an arrow key).
        _charSwallow.OnKeyDown();
        // The window already offered a key it forwards to the EDIT; offering it again would run every
        // handler twice.
        if (_keyDivertedToEdit)
            return false;
        bool byPointer = !FocusedControlYieldsKeys && _inputRouter?.HandleKeyboardPointerKey(keyCode) == true;
        if (!byPointer && !OfferKeyDownToPreview(keyCode))
            return false;
        _charSwallow.OnKeyDownSwallowed();
        return true;
    }

    /// <summary>True when this WM_CHAR belongs to a key <see cref="DispatchKeyDownChord"/> claimed.</summary>
    internal bool SwallowChar() => _charSwallow.OnChar();

    /// <summary>
    /// Drops the WM_CHAR queued for the key being handled: a control that used the key as a command and moved the focus
    /// would else see it typed into the field that has the focus now.
    /// </summary>
    internal void DropQueuedChar() => _charSwallow.OnKeyDownSwallowed();

    /// <summary>
    /// The key message handled last, here or in a focused TextBox's EDIT: its virtual-key code and its lParam, which holds
    /// the scan code and the repeat that <see cref="Control.OnKeyDown"/> does not pass on.
    /// </summary>
    internal (int VirtualKey, IntPtr Flags) LastKeyMessage { get; private set; }

    /// <summary>Runs <paramref name="send"/>, which forwards a key the window has already offered to the
    /// preview hooks on to a TextBox's native EDIT.</summary>
    internal void WithKeyDivertedToEdit(Action send)
    {
        _keyDivertedToEdit = true;
        try
        {
            send();
        }
        finally
        {
            _keyDivertedToEdit = false;
        }
    }

    /// <summary>
    /// Hands a key-down this window received to the native EDIT of a TextBox that has the focus: the preview hooks were
    /// offered it already.
    /// </summary>
    internal void SendKeyDownToEdit(TextBox box, int virtualKey, IntPtr flags)
    {
        if (InputState.IsSelectAll(virtualKey))
        {
            box.SelectAllByKey(virtualKey);
            DropQueuedChar();
            return;
        }
        WithKeyDivertedToEdit(() =>
            NativeMethods.SendMessage(box.NativeEditHandle, NativeConstants.WM_KEYDOWN, virtualKey, flags)
        );
        box.SyncAndInvalidate();
    }

    /// <summary>
    /// Offers an Alt chord that arrived as WM_SYSKEYDOWN to the same preview hooks a WM_KEYDOWN chord reaches.
    /// Alt itself and F10 keep their menubar meaning and are never offered. A claimed chord arms the swallow of
    /// this keystroke's WM_SYSCHAR, which DefWindowProc would turn into SC_KEYMENU and a beep.
    /// </summary>
    internal bool DispatchSystemChord(int keyCode, bool ctrl, bool shift, bool alt)
    {
        _sysCharSwallow.OnKeyDown();
        if (!alt || keyCode == VirtualKeys.Alt || keyCode == VirtualKeys.F10)
            return false;
        if (!DispatchPreviewChord(new KeyChord(keyCode, ctrl, shift, Alt: true)))
            return false;
        _sysCharSwallow.OnKeyDownSwallowed();
        return true;
    }

    /// <summary>True while the focused control records keys (a listening HotkeyInput).</summary>
    internal bool FocusedControlYieldsKeys => _inputRouter?.FocusedControl?.YieldsPreviewChords == true;

    /// <summary>True while a modal overlay (a dialog, drawer or sheet) holds this window's focus scope.</summary>
    public bool HasModalOverlay => _inputRouter?.HasModalOverlay == true;

    /// <summary>
    /// True while something is open over this window that takes keys before what lies below it: a menu, a popover, a dialog, a
    /// select's list. A tooltip is none. A <see cref="PreviewKeyDown"/> listener that acts on Escape or on plain keys leaves them
    /// alone then.
    /// </summary>
    public bool HasOpenOverlay =>
        _inputRouter is { } router && (router.HasModalOverlay || router.OpenOverlays.Any(overlay => overlay is not Tooltip));

    /// <summary>
    /// The WM_KEYDOWN preview step: app zoom and the preview hooks, skipped while the focused control
    /// yields. True means the key was claimed and must be swallowed.
    /// </summary>
    internal bool OfferKeyDownToPreview(int vk)
    {
        if (FocusedControlYieldsKeys)
            return false;
        // The guard lets a window with no zoom and neither hook skip the three InputState reads on
        // every keystroke.
        if (!AppZoom.Enabled && AppPreviewKeyDown is null && PreviewKeyDown is null)
            return false;
        var chord = new KeyChord(vk, InputState.IsKeyDown(0x11), InputState.IsKeyDown(0x10), InputState.IsKeyDown(0x12));
        // A shortcut that moves focus reads LastInputWasKeyboard for its ring, and the router has not seen this key yet.
        _inputRouter?.MarkKeyboardInput();
        return DispatchPreviewChord(chord);
    }

    /// <summary>
    /// Hands an Alt-held key (WM_SYSKEYDOWN) to the yielding focused control, and arms the WM_SYSCHAR
    /// swallow so DefWindowProc neither beeps nor opens the system menu.
    /// </summary>
    internal void DeliverYieldedSystemKey(int vk)
    {
        _sysCharSwallow.OnKeyDown();
        _sysCharSwallow.OnKeyDownSwallowed();
        _inputRouter?.DisarmAlt();
        _inputRouter?.HandleKeyDown(vk);
    }

    /// <summary>Hands a key release to the yielding focused control, disarming Alt so the release opens no menu bar.</summary>
    internal void DeliverYieldedKeyUp(int vk)
    {
        _inputRouter?.DisarmAlt();
        _inputRouter?.HandleKeyUp(vk);
    }

    /// <summary>Ends a recording when the window loses activation; Alt+Tab moves no focus inside the window.</summary>
    internal void OnDeactivatedForInput()
    {
        if (_inputRouter?.FocusedControl is { YieldsPreviewChords: true } recorder)
            recorder.OnYieldInterrupted();
    }

    /// <summary>True when this WM_SYSCHAR belongs to a chord <see cref="DispatchSystemChord"/> claimed.</summary>
    internal bool SwallowSysChar() => _sysCharSwallow.OnChar();

    /// <summary>WM_SYSKEYDOWN's context code: set when Alt was held as the key went down.</summary>
    internal static bool AltContext(IntPtr lParam) => (lParam.ToInt64() & (1L << 29)) != 0;

    /// <summary>
    /// Optional custom title bar. When non-null the OS caption is suppressed
    /// and the window paints its own title strip, drag area, and system
    /// buttons. Setting back to null returns to the native OS caption.
    /// </summary>
    public WindowTitleBar? TitleBar
    {
        get => _titleBar;
        set
        {
            if (ReferenceEquals(_titleBar, value))
                return;
            if (_titleBar is not null)
                Remove(_titleBar);
            _titleBar = value;
            if (_titleBar is not null)
            {
                _titleBar.WindowActive = _isActive;
                _titleBar.SetMaximizedState(IsMaximized);
                Add(_titleBar);
            }
            RefreshFrame(activate: false);
            if (Handle != IntPtr.Zero)
            {
                FillChildren();
                InvalidateVisual();
            }
        }
    }

    /// <summary>The logical height <see cref="TitleBar"/> takes off the top of the client area: none while it is hidden.</summary>
    internal int TitleStripHeight => _titleBar is { Visible: true } ? _chrome.TitleBarHeight : 0;

    /// <summary>
    /// Has Windows compute the non-client area again, for a title bar that came or went. SetWindowPos activates the window
    /// unless told not to.
    /// </summary>
    private void RefreshFrame(bool activate)
    {
        uint flags =
            NativeConstants.SWP_NOMOVE
            | NativeConstants.SWP_NOSIZE
            | NativeConstants.SWP_NOZORDER
            | NativeConstants.SWP_FRAMECHANGED
            | (activate ? 0u : NativeConstants.SWP_NOACTIVATE);
        FrameRefreshFlagsForTest = flags;
        if (Handle != IntPtr.Zero)
            NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, flags);
    }

    /// <summary>Test seam: the SetWindowPos flags of the last frame refresh, also noted for a window without a handle.</summary>
    internal uint? FrameRefreshFlagsForTest { get; private set; }

    /// <summary>Whether the user can resize the window. Drives <c>WS_THICKFRAME</c>.</summary>
    public bool CanResize { get; set; } = true;

    /// <summary>Whether the user can minimize the window. Drives <c>WS_MINIMIZEBOX</c>.</summary>
    public bool CanMinimize { get; set; } = true;

    /// <summary>Whether the user can maximize the window. Drives <c>WS_MAXIMIZEBOX</c>.</summary>
    public bool CanMaximize { get; set; } = true;

    /// <summary>
    /// How <see cref="Show"/> puts this window on screen: activated (the default), maximized,
    /// visible but never focused, or realized-but-hidden. <c>WS_EX_NOACTIVATE</c> alone does NOT stop
    /// <c>SW_SHOWNORMAL</c> from activating, so the show flag is the only thing that decides this.
    /// Must be set before <see cref="Show"/>; it is read once, there.
    /// </summary>
    /// <remarks>
    /// A window shown <see cref="WindowShowMode.Inactive"/> becomes active when it is clicked, as any other. One that must
    /// never take the keyboard from the window in front (a toolbar over another program) also adds
    /// <c>WS_EX_NOACTIVATE</c> (0x08000000) in <see cref="GetWindowExStyle"/>: its buttons then click without activating
    /// it. Only a control that is typed into (<see cref="Control.TakesTextInput"/>) still activates it, each time it is
    /// clicked or code moves the focus to it, because the keys would go to the other window otherwise. A focus that such a
    /// control only gets back, or takes over from a control that went away, does not.
    /// </remarks>
    public WindowShowMode ShowMode { get; set; } = WindowShowMode.Activated;

    /// <summary>True when the window currently has activation. Updated from <c>WM_ACTIVATE</c>.</summary>
    public bool IsActive => _isActive;

    /// <summary>Test seam: how many times a control's focus asked the OS for the keyboard on this window's behalf.</summary>
    internal int NativeFocusGrabsForTest { get; private set; }

    /// <summary>Whether this is a window styled <c>WS_EX_NOACTIVATE</c> that something else has yet to activate.</summary>
    internal bool StaysInactive => !_isActive && (GetWindowExStyle() & NativeConstants.WS_EX_NOACTIVATE) != 0;

    /// <summary>Whether the focus is only going back to a control of a window that <see cref="StaysInactive"/>.</summary>
    internal bool LeavesKeyboardOnRestore => StaysInactive && _inputRouter is { IsRestoringFocus: true };

    /// <summary>
    /// Takes the OS keyboard focus to this window for a control that has no HWND of its own. SetFocus also activates the
    /// window it is given, so one that <see cref="StaysInactive"/> does without, unless the control is typed into: a
    /// press on its button would otherwise take the keyboard from the window the user works in.
    /// </summary>
    internal void FocusOwnHandle(Control? control)
    {
        if (LeavesKeyboardOnRestore || (StaysInactive && control is not { TakesTextInput: true }))
            return;
        NativeFocusGrabsForTest++;
        if (Handle != IntPtr.Zero)
            TakeNativeFocus(Handle);
    }

    /// <summary>True when the window is in its maximized state.</summary>
    public bool IsMaximized => Handle != IntPtr.Zero && NativeMethods.IsZoomed(Handle);

    /// <summary>True when the window is currently minimized.</summary>
    public bool IsMinimized => _minimizedOverrideForTest ?? (Handle != IntPtr.Zero && NativeMethods.IsIconic(Handle));

    /// <summary>
    /// The window's show state, tracked from <c>WM_SIZE</c>. <see cref="IsMaximized"/>/<see cref="IsMinimized"/>
    /// answer the same question by querying the OS on demand; this is the value <see cref="StateChanged"/>
    /// reports, so a listener and a poller never disagree.
    /// </summary>
    public WindowState State { get; private set; } = WindowState.Normal;

    /// <summary>
    /// Raised when the window moves, with the client area's top-left corner in SCREEN coordinates and
    /// PHYSICAL pixels — the units every screen-coordinate Win32 API speaks. Not raised for a move that
    /// lands on the position already reported. <see cref="Control.X"/>/<see cref="Control.Y"/> are layout
    /// coordinates inside a parent and stay 0 on a top-level window; this is the window's real position.
    /// </summary>
    public event Action<int, int>? Moved;

    /// <summary>
    /// Raised when the client area is resized, in LOGICAL units — matching what layout and
    /// <see cref="Control.Width"/>-style measurements use, rather than the physical pixels
    /// <c>WM_SIZE</c> carries. Not raised for a resize to the extent already reported, nor while
    /// minimizing (which reports a 0×0 client area).
    /// </summary>
    public event Action<int, int>? Resized;

    private Action<FrameTimings>? _frameTimed;

    /// <summary>
    /// Raised on the UI thread once per painted frame, after the paint has ended, with what the frame cost. The
    /// counter is on exactly while the event has a subscriber: a window nobody subscribes to reads no timestamp.
    /// The handler's own time is in no counter, and a handler that invalidates or lays out the window causes the
    /// next frame. Popup windows report nothing.
    /// </summary>
    public event Action<FrameTimings>? FrameTimed
    {
        add
        {
            bool wasEmpty = _frameTimed is null;
            _frameTimed += value;
            if (wasEmpty && _frameTimed is not null)
                FrameTimer.TurnOn();
        }
        remove
        {
            _frameTimed -= value;
            if (_frameTimed is null)
                FrameTimer.TurnOff();
        }
    }

    internal FrameTimer FrameTimer { get; } = new();

    /// <summary>Raised when <see cref="State"/> actually changes. Repeated restores or maximizes are collapsed.</summary>
    public event Action<WindowState>? StateChanged;

    /// <summary>The application gained (true) or lost (false) the foreground, from <c>WM_ACTIVATEAPP</c>. The message
    /// reaches every top-level window of the process, so a host subscribes on one window.</summary>
    public event Action<bool>? AppActivationChanged;

    /// <summary>
    /// Raised before the window is torn down, giving a handler the chance to veto the close by setting
    /// <see cref="WindowClosingEventArgs.Cancel"/>. Raised for every close the user asks for — the
    /// caption X, Alt+F4, the taskbar, and <see cref="RequestClose"/> — and NOT for
    /// <see cref="Close"/>, which is the unconditional close (the pair
    /// <see cref="Tabs.TabControl.RemoveTabAt"/> and <see cref="Tabs.TabControl.RequestCloseTab"/>
    /// already draw in this framework).
    ///
    /// <para>A handler that throws is treated as a veto, matching
    /// <see cref="Tabs.TabControl.RequestCloseTab"/>: a bug in consumer code must not become a silent
    /// discard of the user's work. Handlers run inside the window procedure, so a handler that blocks
    /// — a modal confirmation, say — blocks the close until it answers, which is the intended shape.</para>
    /// </summary>
    public event Action<WindowClosingEventArgs>? Closing;

    // Set once a close has been approved (asked about, or asked for unconditionally through Close),
    // and consumed by the WM_CLOSE that carries it out, so one close is never put to Closing twice.
    // Cleared when a handle is realized: an approval on a window with no HWND posts nothing, and must
    // not survive to let the first X the user ever clicks skip the gate.
    private bool _closeApproved;

    /// <summary>
    /// Whether this window blurs its own content, in addition to the flat
    /// <see cref="ThemeTokens.ScrimOwnerDim"/> tint, while blocked by a modal <c>WindowDialog</c>
    /// (default <c>true</c>). The dialog's own backdrop blur is same-window Direct2D and cannot
    /// reach across HWNDs, so this pushes an equivalent blur into the OWNER's own paint. Skipped
    /// while <see cref="IsMinimized"/> (nothing is visible, so the per-frame blur cost buys
    /// nothing) or when set <c>false</c> — either case falls back to the flat dim alone.
    /// </summary>
    public bool DisabledBackdropBlur { get; set; } = true;

    // ── Window commands ──

    /// <summary>Hide the existing window without closing it or disposing its controls.</summary>
    public void Hide()
    {
        if (Handle != IntPtr.Zero)
            Visible = false;
    }

    /// <summary>Minimize the window.</summary>
    public void Minimize()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.SendMessage(Handle, NativeConstants.WM_SYSCOMMAND, (IntPtr)NativeConstants.SC_MINIMIZE, IntPtr.Zero);
    }

    /// <summary>Maximize the window.</summary>
    public void Maximize()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.SendMessage(Handle, NativeConstants.WM_SYSCOMMAND, (IntPtr)NativeConstants.SC_MAXIMIZE, IntPtr.Zero);
    }

    /// <summary>Restore the window from maximized or minimized to normal state.</summary>
    public void Restore()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.SendMessage(Handle, NativeConstants.WM_SYSCOMMAND, (IntPtr)NativeConstants.SC_RESTORE, IntPtr.Zero);
    }

    /// <summary>
    /// Bring the window to the foreground, un-minimizing it first if needed (without dropping a maximized
    /// state). Intended for "reactivate the app" entry points such as a tray-icon click. SetForegroundWindow
    /// usually succeeds from a tray click because that click is the app's last input event.
    /// </summary>
    public void Activate()
    {
        if (Handle == IntPtr.Zero)
            return;
        if (DrivenWithoutFocus)
        {
            // A driven process beside a person at work: noted as the active window, neither shown nor raised.
            TakeForeground(Handle);
            return;
        }

        NativeMethods.ShowWindow(Handle, NativeMethods.IsIconic(Handle) ? NativeConstants.SW_RESTORE : NativeConstants.SW_SHOW);
        Visible = true;
        NativeMethods.SetForegroundWindow(Handle);
        // Hidden and shown again without another window becoming active in between, it lost the keyboard focus but gets no
        // WM_ACTIVATE, which would give it back; every key would then arrive as a WM_SYSKEYDOWN that nothing handles.
        if (NativeFocus() == IntPtr.Zero && ForegroundWindow() == Handle)
            TakeNativeFocus(Handle);
    }

    /// <summary>Toggle between maximized and normal state.</summary>
    public void ToggleMaximize()
    {
        if (IsMaximized)
            Restore();
        else
            Maximize();
    }

    /// <summary>
    /// Force a chrome re-resolve — repaints all chrome-driven surfaces and
    /// resends DWM attributes for the native caption (when no custom
    /// <see cref="TitleBar"/> is set).
    /// </summary>
    public void RefreshChrome()
    {
        if (Handle == IntPtr.Zero)
            return;
        ApplyWindowTheme();
        _titleBar?.InvalidateBoxStyleNow();
        FillChildren();
        InvalidateVisual();
    }

    // ── Style + class ──

    protected override string GetWindowClassName() => "DarkraiseWindow";

    protected override string? GetWindowText() => Title;

    protected override uint GetExtraClassStyle() => NativeConstants.CS_HREDRAW | NativeConstants.CS_VREDRAW;

    protected override uint GetWindowStyle()
    {
        uint style =
            NativeConstants.WS_OVERLAPPED
            | NativeConstants.WS_CAPTION
            | NativeConstants.WS_SYSMENU
            | NativeConstants.WS_CLIPCHILDREN
            | NativeConstants.WS_CLIPSIBLINGS;
        if (CanResize)
            style |= NativeConstants.WS_THICKFRAME;
        if (CanMinimize)
            style |= NativeConstants.WS_MINIMIZEBOX;
        if (CanMaximize)
            style |= NativeConstants.WS_MAXIMIZEBOX;
        return style;
    }

    protected override uint GetWindowExStyle() => 0;

    /// <summary>
    /// A Window always hosts a retained tree, but content assigned before <see cref="Show"/> was
    /// attached while this window had neither a handle nor an OwnerWindow, so
    /// <c>ContainerControl.Add</c> could not mark it. Mark it before the base walk, which hands
    /// every unmarked child a real HWND that nothing ever destroys. Such orphans stay 0x0 at
    /// 96 DPI, but the DPI-growth resize in <see cref="Show"/> arranges them once through the HWND
    /// branch of <c>ArrangeOverride</c> — logical bounds passed to <c>MoveWindow</c> as physical
    /// pixels — leaving unpainted rectangles that WS_CLIPCHILDREN punches out of the retained frame.
    /// </summary>
    protected override void OnHandleCreated()
    {
        // Show() after a close creates a new handle: the window is live again.
        _zoomGate.IsClosed = false;
        _zoomGate.DiscardPending();
        _closeApproved = false;
        // A window counts as active until a WM_ACTIVATE says it is not, and one shown without activation gets none.
        if (ShowMode == WindowShowMode.Inactive)
            UpdateActiveState(false);
        OwnerWindow = this;
        PropagateRetainedMode();
        base.OnHandleCreated();
    }

    public void Show()
    {
        UiZoomCoordinator.EnsureInstalled();
        if (Handle == IntPtr.Zero)
        {
            int x = X != 0 ? X : CW_USEDEFAULT;
            int y = Y != 0 ? Y : CW_USEDEFAULT;
            int w = Width != 0 ? Width : CW_USEDEFAULT;
            int h = Height != 0 ? Height : CW_USEDEFAULT;
            CreateHandleCore(OwnerHandle, x, y, w, h);

            // The monitor's DPI is only known once the window exists; grow an explicitly
            // sized window so its size renders at the intended physical size.
            UpdateDpiScale();
            float sizeScale = SizeScale;
            if (ResizesAfterCreate(sizeScale))
                NativeMethods.SetWindowPos(
                    Handle,
                    IntPtr.Zero,
                    0,
                    0,
                    DpiUtil.ToPhysical(Width, sizeScale),
                    DpiUtil.ToPhysical(Height, sizeScale),
                    NativeConstants.SWP_NOMOVE | NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
                );

            // The system cascades a window it places without regard to the growth above, which can then run past the
            // work area's edges; a position the caller chose is the caller's to keep.
            if (KeepsInsideWorkArea)
                KeepInsideWorkArea();
        }

        FrameScheduler = new FrameScheduler(this);

        ApplyWindowTheme();
        SubscribeToAmbientChanges();

        _inputRouter = new InputRouter(this);

        // Refreshed unconditionally, not only in the handle-zero branch above: a Show() entered with an
        // already-created handle would otherwise hand the render target a stale/default _dpiScale.
        UpdateDpiScale();

        D2DFactoryManager.Initialize();
        _d2dManager = new D2DRenderTargetManager(Handle, () => _dpiScale);
        _d2dManager.Create();
        _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext, _d2dManager);

        OwnerWindow = this;
        PropagateRetainedMode();

        // Force a non-client recompute so a TitleBar assigned before Show()
        // takes effect on the very first frame.
        //
        // The NOACTIVATE arm matters: SetWindowPos activates unless asked not to, and it does so even
        // on a window that has not been shown yet — measured, this call alone took the foreground
        // before ShowWindow ran, which would leave SW_SHOWNOACTIVATE below with nothing to prevent.
        WindowShowMode showMode = DrivenShowMode(ShowMode);
        if (DrivenCloaked && DrivenWithoutFocus && DrivenPopupsOffScreen && !TryCloak())
            showMode = WindowShowMode.Hidden;
        if (_titleBar is not null)
            RefreshFrame(activate: showMode is WindowShowMode.Activated or WindowShowMode.Maximized);

        // SW_SHOWNOACTIVATE suppresses activation but NOT visibility — a window shown that way still
        // appears over whatever the user is looking at, which is why Hidden exists as its own mode.
        NativeMethods.ShowWindow(
            Handle,
            showMode switch
            {
                WindowShowMode.Hidden => NativeConstants.SW_HIDE,
                WindowShowMode.Inactive => NativeConstants.SW_SHOWNOACTIVATE,
                // Nothing is on screen until this call, so SW_MAXIMIZE puts the window up already
                // maximized: no normal-size frame, and no restore-to-maximize animation. The WM_SIZE
                // it raises carries SIZE_MAXIMIZED, so State and the title bar's glyph are correct
                // from the first frame without any extra wiring.
                WindowShowMode.Maximized => NativeConstants.SW_MAXIMIZE,
                _ => NativeConstants.SW_SHOWNORMAL,
            }
        );
        NativeMethods.UpdateWindow(Handle);

        FillChildren();
        RegisterShown();
        RegisterLive();
    }

    // CreateWindowEx sends its first WM_GETMINMAXINFO before WM_CREATE binds this object, so the system caps the size
    // at the screen there; a hidden window takes its requested size again once HandleGetMinMaxInfo answers.
    internal bool ResizesAfterCreate(float sizeScale) =>
        Width != 0 && Height != 0 && (sizeScale != 1f || ShowMode == WindowShowMode.Hidden);

    // A hidden window is never seen, so it keeps the size it asked for even where that passes the work area.
    internal bool KeepsInsideWorkArea => X == 0 && Y == 0 && ShowMode != WindowShowMode.Hidden;

    /// <summary>
    /// <paramref name="window"/> shrunk to fit <paramref name="workArea"/>, then moved the least distance that puts
    /// it inside, both in physical screen pixels. An empty work area (a failed lookup) changes nothing.
    /// </summary>
    internal static RECT FitInsideWorkArea(RECT window, RECT workArea)
    {
        if (workArea.Width <= 0 || workArea.Height <= 0)
            return window;
        int width = Math.Min(window.Width, workArea.Width);
        int height = Math.Min(window.Height, workArea.Height);
        int left = Math.Clamp(window.Left, workArea.Left, workArea.Right - width);
        int top = Math.Clamp(window.Top, workArea.Top, workArea.Bottom - height);
        return new RECT(left, top, left + width, top + height);
    }

    private void KeepInsideWorkArea()
    {
        if (!NativeMethods.GetWindowRect(Handle, out var current))
            return;
        var fitted = FitInsideWorkArea(current, ScreenArea.GetWorkArea(Handle));
        if (!fitted.Equals(current))
            NativeMethods.SetWindowPos(
                Handle,
                IntPtr.Zero,
                fitted.Left,
                fitted.Top,
                fitted.Width,
                fitted.Height,
                NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
            );
    }

    /// <summary>Repaints so a frozen reduced-motion indicator gets a paint pass to re-arm on.</summary>
    private void OnMotionSettingsChanged() => InvalidateVisual();

    private void SubscribeToAmbientChanges()
    {
        ThemeManager.TokensChanged += ApplyWindowTheme;
        MotionSettings.Changed += OnMotionSettingsChanged;
        // A close retired the timer; showing the window again restores "on exactly while subscribed".
        FrameTimer.Revive();
        if (_frameTimed is not null)
            FrameTimer.TurnOn();
    }

    /// <summary>
    /// Drop the static-event subscriptions taken at <see cref="Show"/>. Runs on WM_CLOSE and again on
    /// WM_DESTROY (which some destructions reach without WM_CLOSE), so it must stay idempotent — it is,
    /// because removing a handler that is not subscribed is a no-op.
    ///
    /// <para>Deliberately NOT run from <see cref="Close"/>: that only posts WM_CLOSE, and the window is
    /// live and on screen until the message is dispatched. Unsubscribing there left the window deaf to
    /// theme and motion changes for that whole interval, and permanently deaf when there was no HWND to
    /// post to at all.</para>
    /// </summary>
    internal void UnsubscribeFromAmbientChanges()
    {
        FrameTimer.Retire();
        ThemeManager.TokensChanged -= ApplyWindowTheme;
        MotionSettings.Changed -= OnMotionSettingsChanged;
        // Taken by CreateHandle and dropped by DestroyHandle, which a window destroyed by its owner's
        // cascade (WM_DESTROY without WM_CLOSE) never reaches.
        ThemeManager.TokensChanged -= OnThemeChanged;
    }

    /// <summary>
    /// Apply DWM attributes from the current theme + chrome. Used both at
    /// startup and on theme switches.
    /// </summary>
    private void ApplyWindowTheme()
    {
        // Resolved ahead of the Handle guard below so PushedCornerPreferenceForTest can observe a
        // Radius change even for the HWND-free windows unit tests construct directly (mirrors
        // Popover.OnThemeChanged / PopupChrome.RoundCorners, which are themselves no-ops on a zero
        // handle, so doing this first costs nothing live). Exposure this reorder introduces that the
        // Popover precedent never had to weigh: Tokens now evaluates on the zero-handle path too, and
        // Tokens.get => ThemeManager.Current throws InvalidOperationException before Initialize() has
        // run. Benign today — every call site here (startup after Show(), and TokensChanged, which
        // only fires from inside ThemeManager once initialized) implies an initialized ThemeManager —
        // but a future reorder elsewhere in this method should re-check that invariant still holds.
        _pushedCornerPreference = PopupChrome.CornerPreferenceFor(Tokens.RadiusAxis);
        _cornerPreferencePushCount++;

        if (Handle == IntPtr.Zero)
            return;
        var isDark = ThemeManager.Theme == AppTheme.Dark;

        int useDarkMode = isDark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeConstants.DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDarkMode, sizeof(int));

        int cornerPref = _pushedCornerPreference;
        DwmSafe.SetWindowAttribute(Handle, NativeConstants.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

        // When a custom TitleBar is installed the OS caption is hidden via
        // WM_NCCALCSIZE, so DWM caption attributes are irrelevant. We only
        // push them when relying on the native caption.
        if (_titleBar is null)
        {
            uint captionColor = ColorToColorRef(ResolveNativeCaptionColor(isDark, _isActive));
            DwmSafe.SetWindowAttribute(Handle, NativeConstants.DWMWA_CAPTION_COLOR, ref captionColor, sizeof(uint));
        }

        // Border line color comes from the resolved chrome color (theme
        // WindowBorderColor with intensity-driven accent tint, or a per-window
        // BorderColor override). DWMWA_BORDER_COLOR sets only the frame line's
        // color; the painted client-area border carries the thickness.
        var borderColor = ColorToColorRef(_chrome.ResolveBorderColor(Tokens));
        DwmSafe.SetWindowAttribute(Handle, NativeConstants.DWMWA_BORDER_COLOR, ref borderColor, sizeof(uint));

        var textColor = ColorToColorRef(_chrome.ResolveCaptionForeground(Tokens, _isActive));
        DwmSafe.SetWindowAttribute(Handle, NativeConstants.DWMWA_TEXT_COLOR, ref textColor, sizeof(uint));
    }

    /// <summary>
    /// Native (DWM) caption color when no custom <see cref="TitleBar"/> is installed. Extracted
    /// from <see cref="ApplyWindowTheme"/> — the DWM attribute call needs a live HWND and isn't
    /// testable, but this pure computation of the color itself is.
    /// </summary>
    internal Color ResolveNativeCaptionColor(bool isDark, bool isActive)
    {
        if (Tokens.AccentTitleBar)
            // Same composited subtle recipe as the managed caption strip (WindowChrome.
            // ResolveCaptionBackground) — DWM must never receive a near-solid accent;
            // window-shell.md's Do/Don't calls that out by name (close-hover signal).
            return _chrome.ResolveCaptionBackground(Tokens, isActive);

        var accent = Tokens.Primary.Base;
        float ratio = MathF.Max(0, MathF.Min(1, _chrome.DwmCaptionAccentRatio));
        return isDark ? BlendColors(accent, Tokens.Surface1, ratio + 0.05f) : BlendColors(accent, Tokens.Surface1, ratio); // was a raw-white literal (§M M23)
    }

    private static uint ColorToColorRef(Color c) => (uint)(c.R | (c.G << 8) | (c.B << 16));

    private static Color BlendColors(Color a, Color b, float ratio)
    {
        var inv = 1f - ratio;
        return new Color(
            (byte)Math.Clamp(a.R * ratio + b.R * inv, 0, 255),
            (byte)Math.Clamp(a.G * ratio + b.G * inv, 0, 255),
            (byte)Math.Clamp(a.B * ratio + b.B * inv, 0, 255)
        );
    }

    protected internal override void OnThemeChanged()
    {
        ApplyWindowTheme();
        base.OnThemeChanged();
        _d2dContext?.ClearBrushCache();
        BatchHostLayouts(() =>
        {
            PropagateThemeChange(this);
            // Token-derived corner radii (Radius axis) and any re-measured content
            // only settle after a fresh measure/arrange pass — laying the window out
            // on every theme change keeps the tree consistent with the new tokens.
            // Queued, so it also absorbs every child's own host-layout request.
            LayoutHost(this);
        });
        InvalidateVisual();
    }

    private static void PropagateThemeChange(ContainerControl container)
    {
        foreach (var child in container.Children)
        {
            child.OnThemeChanged();
            if (child is ContainerControl cc)
                PropagateThemeChange(cc);
            child.RunTokenBindings();
        }
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        if (Layout is null)
            FillChildren();
    }

    public override void PerformLayout()
    {
        InvalidateVisual();
        // The window lays its body out via FillChildren, which accounts for the
        // custom title bar; the layout-manager path only applies when one is
        // explicitly assigned. Routing through here keeps RequestHostLayout
        // callers correct when an expanding control's render host is the Window.
        if (Layout is null)
            FillChildren();
        else
            base.PerformLayout();
    }

    private void FillChildren()
    {
        if (Handle == IntPtr.Zero)
            return;

        NativeMethods.GetClientRect(Handle, out var rect);
        ArrangeClientArea(ToLogical(rect.Width), ToLogical(rect.Height));
    }

    private void ArrangeClientArea(int clientW, int clientH)
    {
        using var layoutScope = FrameTimer.EnterLayout(this);
        try
        {
            ArrangeClientAreaCore(clientW, clientH);
        }
        finally
        {
            // A pass of the window absorbs its pending host layout request, early returns included.
            PendingHostLayout.Clear(this);
        }
    }

    private void ArrangeClientAreaCore(int clientW, int clientH)
    {
        LastLayoutClientSize = (clientW, clientH);

        if (Children.Count == 0)
            return;

        // Every window-level relayout (WM_SIZE, Show, theme, zoom, frame change) lands here, so an assigned
        // Layout must be honoured here too: filling each child to the body stacks a DockLayout's menus,
        // panels and status bar under its Fill child, which then paints over all of them.
        if (Layout is not null)
        {
            ArrangeWithin(new Rectangle(0, 0, clientW, clientH));
            return;
        }

        // When the window is maximized, our WM_NCCALCSIZE leaves a small
        // top padding so the title bar isn't flush with the offscreen edge.
        // FillChildren already operates on the client rect Windows reports,
        // so no extra adjustment is needed here.

        // The client area is always imposed by the OS, never hugged from content, so the window is
        // unconditionally a valid container-query subject for its body.
        ResolveResponsive(clientW, widthIsImposed: true);

        int top = TitleStripHeight;
        if (_titleBar is { Visible: true })
            _titleBar.ArrangeOverride(new Rectangle(0, 0, clientW, top));

        var bodyBounds = new Rectangle(0, top, clientW, clientH - top);
        // A hidden child keeps its last bounds: showing it requests the layout that places it.
        foreach (var child in Children)
        {
            if (child == _titleBar || !child.Visible)
                continue;
            child.ArrangeOverride(bodyBounds);
        }
    }

    /// <summary>Test seam: how many times <see cref="InvalidateVisual"/> has run, observable without a live HWND.</summary>
    internal int InvalidateVisualCountForTest { get; private set; }

    private Rectangle? _pendingDirty;
    private bool _checkSparseUpdate;
    private bool _pendingWholeWindow;

    /// <summary>The logical client size the last window-level layout ran at, or null before one ran.</summary>
    internal (int Width, int Height)? LastLayoutClientSize { get; private set; }

    internal void SetLayoutClientSizeForTest(int width, int height) => LastLayoutClientSize = (width, height);

    /// <summary>While true, invalidations record nothing and reach no <c>InvalidateRect</c>.</summary>
    internal bool InvalidationSuppressed { get; set; }

    internal Rectangle? PendingDirtyForTest => _pendingDirty;

    internal bool PendingWholeWindowForTest => _pendingWholeWindow;

    /// <summary>Whether the pending invalidations include one apart from the rest, so the next paint checks the update region.</summary>
    internal bool SeparatedInvalidationsForTest => _checkSparseUpdate;

    /// <summary>Invalidate the window's contents. Visual-node children call this to repaint.</summary>
    internal void InvalidateVisual()
    {
        if (InvalidationSuppressed)
            return;
        InvalidateVisualCountForTest++;
        _pendingWholeWindow = true;
        if (Handle != IntPtr.Zero)
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
    }

    /// <summary>
    /// Add <paramref name="logicalRect"/> (window client coordinates) to the pending dirty rectangle,
    /// cut to the last layout's client size, and ask Windows to repaint it.
    /// </summary>
    internal unsafe void InvalidateRegion(Rectangle logicalRect)
    {
        if (InvalidationSuppressed)
            return;

        int left = logicalRect.Left,
            top = logicalRect.Top,
            right = logicalRect.Right,
            bottom = logicalRect.Bottom;
        if (LastLayoutClientSize is { } size)
        {
            left = Math.Max(left, 0);
            top = Math.Max(top, 0);
            right = Math.Min(right, size.Width);
            bottom = Math.Min(bottom, size.Height);
        }
        if (right <= left || bottom <= top)
            return;

        if (_pendingDirty is { } pending)
        {
            // A hint only. Windows can add damage unrelated to the visual tree.
            _checkSparseUpdate |= left > pending.Right || right < pending.Left || top > pending.Bottom || bottom < pending.Top;
            left = Math.Min(left, pending.Left);
            top = Math.Min(top, pending.Top);
            right = Math.Max(right, pending.Right);
            bottom = Math.Max(bottom, pending.Bottom);
        }
        _pendingDirty = new Rectangle(left, top, right - left, bottom - top);

        if (Handle != IntPtr.Zero)
        {
            var physical = new RECT(
                (int)MathF.Floor(logicalRect.Left * _dpiScale),
                (int)MathF.Floor(logicalRect.Top * _dpiScale),
                (int)MathF.Ceiling(logicalRect.Right * _dpiScale),
                (int)MathF.Ceiling(logicalRect.Bottom * _dpiScale)
            );
            NativeMethods.InvalidateRect(Handle, (IntPtr)(&physical), false);
        }
    }

    /// <summary>The pending dirty rectangle and whole-window flag, reset to nothing pending.</summary>
    internal (Rectangle? Dirty, bool WholeWindow) TakePendingInvalidation()
    {
        var taken = (_pendingDirty, _pendingWholeWindow);
        _checkSparseUpdate = false;
        _pendingDirty = null;
        _pendingWholeWindow = false;
        return taken;
    }

    /// <summary>The input router for retained-mode input dispatch.</summary>
    internal InputRouter? InputRouter => _inputRouter;

    /// <summary>The control that currently has keyboard focus, or null. FX-02.</summary>
    public Control? FocusedControl => _inputRouter?.FocusedControl;

    /// <summary>The control currently under the pointer per the input router, or null. Internal seam
    /// for hover-containment checks (e.g. ToastStack's leave grace).</summary>
    internal Control? HoveredControl => _inputRouter?.HoveredControl;

    /// <summary>Per-window frame scheduler driving all active TransitionEngines.</summary>
    internal FrameScheduler? FrameScheduler { get; private set; }

    /// <summary>Get the frame scheduler, lazily creating it if the HWND is not yet realized. Lets a
    /// control request continuous ticks (FX-06) or a test drive its tick deterministically before
    /// <see cref="Show"/> has ever run.</summary>
    internal FrameScheduler EnsureFrameScheduler() => FrameScheduler ??= new FrameScheduler(this);

    /// <summary>
    /// Close the window unconditionally, without raising <see cref="Closing"/>. Use
    /// <see cref="RequestClose"/> for a close the user asked for and a handler may veto.
    /// </summary>
    public void Close()
    {
        // The theme and motion subscriptions are NOT dropped here — see UnsubscribeFromAmbientChanges.
        _closeApproved = true;
        if (Handle != IntPtr.Zero)
            NativeMethods.PostMessage(Handle, NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>
    /// Ask to close: raises <see cref="Closing"/> and closes only if no handler vetoed. Returns whether
    /// the close went ahead. This is the programmatic twin of the caption X — route an application's own
    /// Exit/Quit through it so one gate answers for every close gesture instead of each growing its own.
    /// </summary>
    public virtual bool RequestClose()
    {
        if (!RaiseClosing())
            return false;
        Close();
        return true;
    }

    /// <summary>The args instance for one <see cref="Closing"/> raise. Override to carry more than
    /// <see cref="WindowClosingEventArgs.Cancel"/>: a derived class cannot raise a base class's event,
    /// so contributing richer args is how a subclass takes part in this one.</summary>
    protected virtual WindowClosingEventArgs CreateClosingArgs() => new();

    /// <summary>Approve a close once, asking <see cref="Closing"/> unless one is already approved.
    /// False means a handler vetoed.</summary>
    protected bool TryApproveClose()
    {
        if (_closeApproved)
            return true;
        if (!RaiseClosing())
            return false;
        _closeApproved = true;
        return true;
    }

    /// <summary>Drop an approval that was taken but not carried out. A swallowed WM_CLOSE that kept
    /// its approval would let the following gesture skip the veto entirely.</summary>
    protected void DiscardCloseApproval() => _closeApproved = false;

    /// <summary>Returns whether the close may proceed. A throwing handler vetoes — see <see cref="Closing"/>.</summary>
    private bool RaiseClosing()
    {
        var handler = Closing;
        if (handler is null)
            return true;

        var args = CreateClosingArgs();
        try
        {
            handler(args);
        }
        catch (Exception)
        {
            return false;
        }
        return !args.Cancel;
    }

    /// <summary>
    /// Set (or clear with null) the native window icon. Rebuilds and stores the big/small HICONs,
    /// destroying any previous pair. Sends WM_SETICON only when the handle exists — call after Show().
    /// </summary>
    public void SetAppIcon(AppIcon? icon)
    {
        DestroyAppIcons();

        if (icon is not null)
        {
            if (icon.Rasterize(32) is { } big)
                _appIconBig = HIconFactory.CreateHIcon(big.Bgra, big.Width, big.Height);
            if (icon.Rasterize(16) is { } small)
                _appIconSmall = HIconFactory.CreateHIcon(small.Bgra, small.Width, small.Height);
        }

        if (Handle == IntPtr.Zero)
            return;

        NativeMethods.SendMessage(Handle, NativeConstants.WM_SETICON, (IntPtr)NativeConstants.ICON_BIG, _appIconBig);
        NativeMethods.SendMessage(Handle, NativeConstants.WM_SETICON, (IntPtr)NativeConstants.ICON_SMALL, _appIconSmall);
    }

    private void DestroyAppIcons()
    {
        if (_appIconBig != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_appIconBig);
            _appIconBig = IntPtr.Zero;
        }
        if (_appIconSmall != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_appIconSmall);
            _appIconSmall = IntPtr.Zero;
        }
    }

    /// <summary>
    /// Accept files dropped onto this window, routing them to <paramref name="machine"/>. The window
    /// owns the COM plumbing: it wraps the machine in a drop target, registers it against its own HWND,
    /// and keeps both alive for as long as the drop target is enabled.
    ///
    /// <para>
    /// The target lives until <see cref="DisableFileDrop"/> or until the window is destroyed, whichever
    /// comes first; destruction revokes it while the HWND is still valid, so nothing outlives the window.
    /// </para>
    ///
    /// <para>
    /// One target per window. Hit-testing which part of the window a drop landed on is the caller's
    /// job — the state machine reports coordinates and the caller decides what is under them.
    /// </para>
    ///
    /// <para>
    /// Call this from the thread that owns the window: it initializes OLE for the calling thread's
    /// apartment, and calling from another thread will either throw or misroute drop callbacks.
    /// </para>
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The window has not been realized, or a target is already registered.
    /// </exception>
    public void EnableFileDrop(DropTargetStateMachine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        if (Handle == IntPtr.Zero)
            throw new InvalidOperationException(
                "The window must be realized before file drop can be enabled; call this after Show()."
            );
        if (_dropTarget is not null)
            throw new InvalidOperationException("This window already accepts file drops; call DisableFileDrop first.");

        // S_FALSE (1) means this thread was already initialized, which is a success. Only a negative
        // HRESULT is a failure.
        int hr = NativeMethods.OleInitialize(IntPtr.Zero);
        if (hr < 0)
            throw Marshal.GetExceptionForHR(hr)!;

        var target = new OleDropTarget(machine);
        IntPtr ptr;
        unsafe
        {
            ptr = (IntPtr)ComInterfaceMarshaller<IDropTarget>.ConvertToUnmanaged(target);
        }
        if (ptr == IntPtr.Zero)
            throw new InvalidOperationException("Could not create a COM wrapper for the drop target.");

        hr = NativeMethods.RegisterDragDrop(Handle, ptr);
        if (hr < 0)
        {
            // Release before throwing: a pointer nobody holds is a leak that no later call can find.
            unsafe
            {
                ComInterfaceMarshaller<IDropTarget>.Free((void*)ptr);
            }
            // Thrown rather than delegated so the compiler sees this branch diverge: the field
            // assignments below must be structurally unreachable with a pointer already freed.
            throw Marshal.GetExceptionForHR(hr)!;
        }

        _dropTarget = target;
        _dropTargetPtr = ptr;
    }

    /// <summary>
    /// Stop accepting dropped files: revokes the OLE registration and releases the COM wrapper.
    /// Idempotent, and safe on a window that never enabled them.
    /// </summary>
    public void DisableFileDrop()
    {
        if (_dropTarget is null)
            return;
        RevokeFileDropCore();
    }

    /// <summary>
    /// Revoke and release, in that order. Called by <see cref="DisableFileDrop"/> and by
    /// TeardownWindowResources — which runs on WM_CLOSE and again on WM_DESTROY, so this must be
    /// idempotent, and which runs BEFORE DestroyHandle, because RevokeDragDrop needs a live HWND
    /// exactly as KillTimer does.
    ///
    /// <para>
    /// After a successful RegisterDragDrop the pointer carries two references: the one ConvertToUnmanaged
    /// took, and the one OLE took when it accepted the registration. RevokeDragDrop releases OLE's; the
    /// Free below releases ours. Exactly one of each, and Free must stay the mirror of the marshaller
    /// call in EnableFileDrop rather than a raw Marshal.Release.
    /// </para>
    /// </summary>
    private void RevokeFileDropCore()
    {
        // Guarded because teardown also runs for a window that was never realized. The release below
        // is guarded by the pointer itself, not the handle: _dropTargetPtr is what records whether a
        // reference is still outstanding, so checking it is what makes this safe to call twice
        // (WM_CLOSE then WM_DESTROY) without a double-free.
        if (Handle != IntPtr.Zero)
            _ = NativeMethods.RevokeDragDrop(Handle);

        if (_dropTargetPtr != IntPtr.Zero)
        {
            unsafe
            {
                ComInterfaceMarshaller<IDropTarget>.Free((void*)_dropTargetPtr);
            }
            _dropTargetPtr = IntPtr.Zero;
        }

        // Cleared last: the managed object must outlive the pointer that wraps it.
        _dropTarget = null;
    }

    /// <summary>
    /// Releases the window's native/render resources: drop target, frame timer, Direct2D targets,
    /// and app icons. Idempotent — runs on WM_CLOSE and again on WM_DESTROY so owner-cascade
    /// destruction (which never sees WM_CLOSE) is covered too.
    /// </summary>
    private void TeardownWindowResources()
    {
        // WM_DESTROY ends a running drag after this, and the end of a drag applies a held zoom to a window with no
        // render target left.
        _zoomGate.IsClosed = true;

        // Before FrameScheduler for no ordering reason of its own, but for the same reason: both need
        // the HWND to still be valid, and this method runs before DestroyHandle.
        RevokeFileDropCore();

        // Release the frame timer while the HWND is still valid — KillTimer would no-op after
        // DestroyHandle.
        FrameScheduler?.ForceStop();
        FrameScheduler = null;
        _d2dContext?.Dispose();
        _d2dContext = null;
        _d2dManager?.Dispose();
        _d2dManager = null;
        DestroyAppIcons();
    }

    /// <summary>
    /// Disposes the managed control tree (content children and the title bar). Without this a
    /// closed window's content graph stays rooted through static registries (binding registry,
    /// EDIT instance map, ThemeManager subscriptions, active toasts) for the process lifetime.
    /// </summary>
    internal void DisposeContentTree()
    {
        DisposeChildren();
        _caretBlinkers.Clear();
        if (_titleBar is not null)
        {
            _titleBar.DisposeChildren();
            _titleBar.Dispose();
            _titleBar = null;
        }
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // Body fill — chrome.Background overrides the theme surface base.
        e.Context.FillRectangle(0, 0, e.ClipBounds.Width, e.ClipBounds.Height, _chrome.ResolveBackground(Tokens));
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // While disabled (blocked by a modal WindowDialog over us), dim the whole window
        // with a scrim so it visibly reads as inactive and the modal stands out. Painted
        // here — after children, before the border — so it covers the entire content.
        // DisabledBackdropBlur augments that dim with a real blur (the same tint, just
        // through FillRoundedRectBackdropBlur instead of a flat fill) — never a substitute
        // for it. Skipped while minimized: nothing is visible, so the per-frame blur cost
        // buys nothing.
        if (_disabledDimmed)
        {
            if (DisabledBackdropBlur && !IsMinimized)
                ctx.FillRoundedRectBackdropBlur(
                    0,
                    0,
                    contentArea.Width,
                    contentArea.Height,
                    Graphics.CornerRadius.Zero,
                    DisabledBackdropBlurAmount,
                    ThemeTokens.ScrimOwnerDim
                );
            else
                ctx.FillRectangle(0, 0, contentArea.Width, contentArea.Height, ThemeTokens.ScrimOwnerDim);
        }

        // Optional painted client-area border, opt-in via WindowChrome.BorderThickness
        // (default 0 = off). The window's edge border is the DWM frame line set in
        // ApplyWindowTheme; this paints at the client edge, which the non-client frame
        // insets from the true window edge, so it reads as an inner accent. Never
        // painted when maximized.
        if (_chrome.BorderThickness > 0 && !IsMaximized && !_isFullScreen)
        {
            var color = _chrome.ResolveBorderColor(Tokens);
            if (_chrome.CornerRadius.HasRounding)
                ctx.DrawRoundedRect(
                    0.5f,
                    0.5f,
                    contentArea.Width - 1f,
                    contentArea.Height - 1f,
                    _chrome.CornerRadius,
                    color,
                    _chrome.BorderThickness
                );
            else
                ctx.DrawRectangle(0.5f, 0.5f, contentArea.Width - 1f, contentArea.Height - 1f, color, _chrome.BorderThickness);
        }

        // Last, so a drag's caption sits above every child, the disabled scrim and the border.
        Input.DragSession.PaintAdorner(this, ctx, contentArea);
    }

    internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)
    {
        // The object id is a DWORD, so a sender may extend it to LPARAM either way; MSAA and every other id fall
        // through to DefWindowProc.
        if (msg == WM_GETOBJECT && (int)(long)lParam == NativeMethods.UiaRootObjectId && Handle != IntPtr.Zero)
        {
            return AutomationRoot.Answer(wParam, lParam);
        }

        if (_automationRoot is not null && msg == UiThreadInvoker.Message)
        {
            UiThreadInvoker.Dispatch(wParam);
            return IntPtr.Zero;
        }

        if (TryHandleNativeText(msg, wParam, lParam, out var nativeTextResult))
            return nativeTextResult;

        // ── Non-client area routing (only when a custom TitleBar is installed) ──
        if (_titleBar is not null)
        {
            switch (msg)
            {
                case NativeConstants.WM_NCCALCSIZE:
                    return HandleNcCalcSize(wParam, lParam);
                case NativeConstants.WM_NCHITTEST:
                    return HandleNcHitTest(lParam);
                case NativeConstants.WM_NCMOUSEMOVE:
                    HandleNcMouseMove(wParam);
                    return IntPtr.Zero;
                case NativeConstants.WM_NCMOUSELEAVE:
                    HandleNcMouseLeave();
                    return IntPtr.Zero;
                case NativeConstants.WM_NCLBUTTONDOWN:
                    return HandleNcLButtonDown(wParam, lParam);
                case NativeConstants.WM_NCLBUTTONUP:
                    return HandleNcLButtonUp(wParam);
                case NativeConstants.WM_NCRBUTTONUP:
                    return HandleNcRButtonUp(lParam);
            }
        }

        // Fires for custom-chrome windows (which need explicit max bounds) and for any window with
        // a minimum size set (so MinWidth/MinHeight are enforced even on a native caption).
        if (msg == NativeConstants.WM_GETMINMAXINFO && HandlesMinMaxInfo)
            return HandleGetMinMaxInfo(lParam);

        if (msg == NativeConstants.WM_ACTIVATE)
        {
            bool activated = unchecked((short)(long)wParam) != NativeConstants.WA_INACTIVE;
            UpdateActiveState(activated);
            if (activated)
                RequestActivationForward(minimized: (wParam.ToInt64() >> 16 & 0xFFFF) != 0);
        }

        if (msg == WM_FORWARD_ACTIVATION)
        {
            if (ModalForwarding.Target(this, IsMinimized, IsEnabledWindow, NativeMethods.IsWindow) is { } target)
                TakeForeground(target.Handle);
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_ACTIVATEAPP)
        {
            bool active = wParam != IntPtr.Zero;
            NotifyAppActivationChanged(active);
            AppActivationChanged?.Invoke(active);
        }

        if (msg == NativeConstants.WM_CAPTURECHANGED)
            NotifyCaptureChanged(lParam);

        if (msg == NativeConstants.WM_NCACTIVATE)
            return HandleNcActivate(wParam, lParam);

        if (msg == NativeConstants.WM_ENABLE)
            UpdateDisabledDim(wParam == IntPtr.Zero); // wParam==FALSE => the window was just disabled

        if (msg == NativeConstants.WM_SYSCOMMAND && _titleBar is not null)
        {
            int cmd = (int)(wParam.ToInt64() & 0xFFF0);
            if (cmd == NativeConstants.SC_MAXIMIZE || cmd == NativeConstants.SC_RESTORE || cmd == NativeConstants.SC_MINIMIZE)
            {
                _titleBar.ClearNcHover();
                _titleBar.ClearNcPress();
                _pressedNcButton = NativeConstants.HTNOWHERE;
            }
        }

        // ── Retained-mode input routing ──
        if (_inputRouter is not null)
        {
            NoteModifierKey(msg, (int)wParam, lParam);
            // The real mouse takes over from a pointer moved by keys, once it moves or presses.
            if (
                msg is >= NativeConstants.WM_MOUSEMOVE and <= NativeConstants.WM_MBUTTONDBLCLK or NativeConstants.WM_MOUSELEAVE
                && _inputRouter.KeyboardPointerKeepsMouse(msg is NativeConstants.WM_MOUSEMOVE or NativeConstants.WM_MOUSELEAVE)
            )
                return IntPtr.Zero;
            switch (msg)
            {
                case NativeConstants.WM_MOUSEMOVE:
                    EnsureClientMouseTracking();
                    _inputRouter.HandleMouseMove(ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    return IntPtr.Zero;
                case NativeConstants.WM_LBUTTONDOWN:
                    _inputRouter.HandleMouseDown(MouseButton.Left, ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    return IntPtr.Zero;
                case NativeConstants.WM_LBUTTONDBLCLK:
                    _inputRouter.HandleMouseDown(MouseButton.Left, ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    _inputRouter.HandleMouseDoubleClick(
                        MouseButton.Left,
                        ToLogical(LowWord(lParam)),
                        ToLogical(HighWord(lParam))
                    );
                    return IntPtr.Zero;
                case NativeConstants.WM_LBUTTONUP:
                    _inputRouter.HandleMouseUp(MouseButton.Left, ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    return IntPtr.Zero;
                case NativeConstants.WM_RBUTTONDOWN:
                    _inputRouter.HandleMouseDown(MouseButton.Right, ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    return IntPtr.Zero;
                case NativeConstants.WM_RBUTTONUP:
                    _inputRouter.HandleMouseUp(MouseButton.Right, ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    return IntPtr.Zero;
                case NativeConstants.WM_RBUTTONDBLCLK:
                    _inputRouter.HandleMouseDown(MouseButton.Right, ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    _inputRouter.HandleMouseDoubleClick(
                        MouseButton.Right,
                        ToLogical(LowWord(lParam)),
                        ToLogical(HighWord(lParam))
                    );
                    return IntPtr.Zero;
                case NativeConstants.WM_MBUTTONDOWN:
                    _inputRouter.HandleMouseDown(MouseButton.Middle, ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    return IntPtr.Zero;
                case NativeConstants.WM_MBUTTONUP:
                    _inputRouter.HandleMouseUp(MouseButton.Middle, ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    return IntPtr.Zero;
                case NativeConstants.WM_MBUTTONDBLCLK:
                    _inputRouter.HandleMouseDown(MouseButton.Middle, ToLogical(LowWord(lParam)), ToLogical(HighWord(lParam)));
                    _inputRouter.HandleMouseDoubleClick(
                        MouseButton.Middle,
                        ToLogical(LowWord(lParam)),
                        ToLogical(HighWord(lParam))
                    );
                    return IntPtr.Zero;
                case NativeConstants.WM_MOUSELEAVE:
                    _trackingMouse = false;
                    _inputRouter.HandleMouseLeave();
                    return IntPtr.Zero;
                case NativeConstants.WM_KEYDOWN:
                {
                    _inputRouter.DisarmAlt();

                    // App-level shortcut preview (e.g. Ctrl+Shift+P) — fires before the key is routed
                    // to the focused control. A TextBox with a native EDIT holds OS focus there, so its
                    // keys never arrive here; its EDIT subclass offers them through the same method.
                    if (DispatchKeyDownChord((int)wParam))
                        return IntPtr.Zero;

                    // An open menu wins keys over a focused field's native EDIT (e.g. Shift+F10 opened
                    // a context menu over a TextBox): skip the EDIT-divert so HandleKeyDown forwards
                    // arrows/type-ahead to the menu overlay instead of the field.
                    if (
                        _inputRouter.FocusedControl is TextBox tb
                        && tb.NativeEditHandle != IntPtr.Zero
                        && !_inputRouter.TopmostOverlayIsMenu
                    )
                    {
                        SendKeyDownToEdit(tb, (int)wParam, lParam);
                        return IntPtr.Zero;
                    }
                    _inputRouter.HandleKeyDown((int)wParam);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_SYSKEYDOWN:
                {
                    if (FocusedControlYieldsKeys)
                    {
                        DeliverYieldedSystemKey((int)wParam);
                        return IntPtr.Zero;
                    }
                    int vk = (int)wParam;
                    bool shift = InputState.IsKeyDown(0x10); // VK_SHIFT
                    // Shift+F10 (F10 is a system key) opens the focused control's context menu.
                    if (vk == VirtualKeys.F10 && shift)
                    {
                        _inputRouter.DisarmAlt();
                        if (_inputRouter.HandleShiftF10())
                            return IntPtr.Zero;
                        break; // no context menu — let DefWindowProc run
                    }
                    // Alt arms here and enters menubar focus on release (WM_KEYUP / WM_SYSKEYUP); F10
                    // toggles now. Consumed so DefWindowProc does not open the system menu. Unhandled (no
                    // Menu in the tree) falls through.
                    if (_inputRouter.HandleSystemKeyDown(vk, IsKeyRepeat(lParam), InputState.IsKeyDown(0x11)))
                        return IntPtr.Zero;
                    // Alt+Down opens a date/time picker's dropdown/popover (bare Down instead steps
                    // the active segment — date-time.md's TimePicker/DatePicker keyboard tables).
                    // Alt-held arrow keys arrive here, never as WM_KEYDOWN, so forward a synthetic key
                    // code to the focused control's OnKeyDown chain rather than the raw VK_DOWN.
                    if (vk == VirtualKeys.Down && InputRouter.BubbleKeyDown(_inputRouter.FocusedControl, VirtualKeys.AltDown))
                        return IntPtr.Zero;
                    if (DispatchSystemChord(vk, InputState.IsKeyDown(0x11), shift, AltContext(lParam)))
                        return IntPtr.Zero;
                    break;
                }
                case NativeConstants.WM_SYSKEYUP:
                {
                    if (FocusedControlYieldsKeys)
                    {
                        DeliverYieldedKeyUp((int)wParam);
                        return IntPtr.Zero;
                    }
                    if (_inputRouter.HandleSystemKeyUp((int)wParam))
                        return IntPtr.Zero;
                    break;
                }
                case NativeConstants.WM_SYSCHAR:
                    if (SwallowSysChar())
                        return IntPtr.Zero;
                    break;
                case NativeConstants.WM_KEYUP:
                {
                    if (FocusedControlYieldsKeys)
                    {
                        DeliverYieldedKeyUp((int)wParam);
                        return IntPtr.Zero;
                    }
                    if (_inputRouter.HandleSystemKeyUp((int)wParam))
                        return IntPtr.Zero;
                    if (_inputRouter.FocusedControl is TextBox tb2 && tb2.NativeEditHandle != IntPtr.Zero)
                    {
                        NativeMethods.SendMessage(tb2.NativeEditHandle, msg, wParam, lParam);
                        return IntPtr.Zero;
                    }
                    _inputRouter.HandleKeyUp((int)wParam);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_CHAR:
                {
                    if (SwallowChar())
                        return IntPtr.Zero;

                    // Same open-menu-wins rule as WM_KEYDOWN, so type-ahead reaches a menu opened over
                    // a focused field instead of typing into that field's native EDIT.
                    if (
                        _inputRouter.FocusedControl is TextBox tb3
                        && tb3.NativeEditHandle != IntPtr.Zero
                        && !_inputRouter.TopmostOverlayIsMenu
                    )
                    {
                        NativeMethods.SendMessage(tb3.NativeEditHandle, msg, wParam, lParam);
                        tb3.SyncAndInvalidate();
                        return IntPtr.Zero;
                    }
                    _inputRouter.HandleChar((char)(int)wParam);
                    return IntPtr.Zero;
                }
                case NativeConstants.WM_MOUSEWHEEL:
                case NativeConstants.WM_MOUSEHWHEEL:
                    HandleRetainedMouseWheel(msg, wParam, lParam);
                    return IntPtr.Zero;
            }
        }

        if (msg == NativeConstants.WM_SETCURSOR && _inputRouter is not null)
        {
            // Drive the cursor from the hit-test code in lParam's low word, NOT from
            // the (possibly stale) client hover: over the NC caption/buttons no
            // WM_MOUSEMOVE fires, so HoveredControl can still point at the last
            // client control and would otherwise leak its cursor onto the caption.
            var hovered = _inputRouter.HoveredControl;
            var resolution = ResolveCursorTarget(
                LowWord(lParam),
                _titleBar is not null,
                hovered?.HoverCursor ?? CursorType.Arrow,
                hovered?.CustomCursor?.Handle
            );
            if (resolution.CustomHandle is { } customHandle)
            {
                SetCursorHandle(customHandle);
                return (IntPtr)1;
            }
            if (resolution.StockId is { } id)
            {
                SetCursorHandle(StockCursorHandle(id));
                return (IntPtr)1;
            }
        }

        if (
            (msg == NativeConstants.WM_CTLCOLOREDIT || msg == NativeConstants.WM_COMMAND)
            && lParam != IntPtr.Zero
            && _nativeChildOwners.TryGetValue(lParam, out var childOwner)
        )
        {
            return childOwner.HandleMessage(msg, wParam, lParam);
        }

        if (FrameScheduler is not null && msg == NativeConstants.WM_TIMER && (int)wParam == Graphics.FrameScheduler.GetTimerId())
        {
            FrameScheduler.Tick();
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_TIMER && (int)wParam == CaretBlinkTimerId)
        {
            _caretBlinkVisible = !_caretBlinkVisible;
            foreach (var blinker in _caretBlinkers)
                blinker.Invalidate();
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_CLOSE)
        {
            // The only place the caption X, Alt+F4 and the taskbar's close reach, so it is where the
            // veto has to be offered — and it has to be offered BEFORE the unsubscribes below, or a
            // vetoed window stays open having permanently stopped restyling.
            if (!TryApproveClose())
                return IntPtr.Zero;
            DiscardCloseApproval();

            // The native close path reaches only here, and without this the static event keeps the
            // whole window graph alive.
            UnsubscribeFromAmbientChanges();
            TeardownWindowResources();
            DestroyHandle();
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_DESTROY)
        {
            // Covers destruction that bypasses WM_CLOSE (e.g. an owner destroying owned windows),
            // so the teardown here must be idempotent with the WM_CLOSE path above. Not a veto point:
            // by WM_DESTROY the window is already going and nothing can call it back.
            _automationRoot?.Disconnect();
            _automationRoot = null;
            UnsubscribeFromAmbientChanges();
            TeardownWindowResources();
            // A drag still running would otherwise outlive its window and refuse every later drag on this thread.
            InputRouter?.HandleCaptureLost();
            // A MenuPopup is an unowned WS_POPUP, so the OS does not destroy it with this window, and a popup's leave
            // animation runs on a WM_TIMER that never fires once the last window's WM_DESTROY has ended the loop.
            _inputRouter?.CloseOverlaysNow();
            DisposeContentTree();
            // Before NotifyWindowDestroyed: that returns early for a window the shutdown registry
            // never held, which is every dialog.
            UnregisterLive();
            if (NotifyWindowDestroyed(this))
                MessageLoop.Exit();
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_ENTERSIZEMOVE)
        {
            _zoomGate.IsInSizeMove = true;
            return base.HandleMessage(msg, wParam, lParam);
        }

        if (msg == NativeConstants.WM_EXITSIZEMOVE)
        {
            _zoomGate.IsInSizeMove = false;
            ApplyPendingZoom();
            return base.HandleMessage(msg, wParam, lParam);
        }

        if (msg == NativeConstants.WM_PAINT)
        {
            HandleRetainedPaint();
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_ERASEBKGND)
            return (IntPtr)1;

        if (msg == NativeConstants.WM_SIZE)
        {
            int w = LowWord(lParam);
            int h = HighWord(lParam);
            bool wasMinimized = State == WindowState.Minimized;
            _d2dManager?.ResizeAndRebind(ref _d2dContext, (uint)w, (uint)h);
            _titleBar?.SetMaximizedState(IsMaximized);
            FillChildren();
            InvalidateVisual();
            RaiseSizeNotifications(wParam, w, h);
            if (wasMinimized && State != WindowState.Minimized)
                RequestActivationForward(minimized: false);
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_MOVE)
        {
            RaiseMoved(LowWord(lParam), HighWord(lParam));
            return base.HandleMessage(msg, wParam, lParam);
        }

        if (msg == NativeConstants.WM_DPICHANGED)
        {
            // LOWORD(wParam) carries the new DPI; adopt it before resizing so the WM_SIZE
            // triggered by SetWindowPos lays out and renders at the new scale.
            AdoptMonitorDpi((uint)LowWord(wParam));
            _d2dManager?.ApplyScale();
            unsafe
            {
                var suggestedRect = (RECT*)lParam;
                NativeMethods.SetWindowPos(
                    Handle,
                    IntPtr.Zero,
                    suggestedRect->Left,
                    suggestedRect->Top,
                    suggestedRect->Width,
                    suggestedRect->Height,
                    NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
                );
            }
            InvalidateVisual();
            return base.HandleMessage(msg, wParam, lParam);
        }

        if (msg == NativeConstants.WM_SETTINGCHANGE)
        {
            // Every top-level window receives its own copy of this broadcast; whichever one
            // processes it first is the one whose Refresh() detects the flip and raises
            // MotionSettings.Changed, which every subscribed window (including this one) reacts to.
            MotionSettings.Refresh();
            var area = lParam == IntPtr.Zero ? null : Marshal.PtrToStringUni(lParam);
            // Only this area signals the apps-theme flip; every other broadcast must not cost a registry read.
            if (string.Equals(area, "ImmersiveColorSet", StringComparison.Ordinal))
                ThemeManager.RefreshSystemTheme();
            return base.HandleMessage(msg, wParam, lParam);
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    // ── Non-client handlers ──

    /// <summary>
    /// Microsoft's recommended NCCALCSIZE pattern (Windows Terminal / VS Code):
    /// trim the proposed window rect by the DPI-aware resize-frame insets on
    /// left/right/bottom only — leaving the top untouched so the caption area
    /// becomes part of our client. When maximized Windows pushes the rect off-
    /// screen by those same insets, so we restore the top inset to keep the
    /// title bar visible against the work area.
    /// </summary>
    private IntPtr HandleNcCalcSize(IntPtr wParam, IntPtr lParam)
    {
        if (wParam == IntPtr.Zero)
            return NativeMethods.DefWindowProcW(Handle, NativeConstants.WM_NCCALCSIZE, wParam, lParam);
        // The client area is the whole window.
        if (_isFullScreen)
            return IntPtr.Zero;

        uint dpi = DpiUtil.WindowDpi(Handle);
        int frameX = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXFRAME, dpi);
        int frameY = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CYFRAME, dpi);
        int padding = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXPADDEDBORDER, dpi);

        unsafe
        {
            var p = (NCCALCSIZE_PARAMS*)lParam;
            p->rgrc0.Right -= frameX + padding;
            p->rgrc0.Left += frameX + padding;
            p->rgrc0.Bottom -= frameY + padding;
            if (NativeMethods.IsZoomed(Handle))
                p->rgrc0.Top += padding + frameY;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Client area, in LOGICAL px, that <see cref="HandleNcCalcSize"/> takes back from a custom-frame
    /// window (one with a <see cref="TitleBar"/> — a native-caption window sizes differently) for a frame at
    /// <paramref name="monitorDpi"/>, in units of <paramref name="uiScale"/>: <c>Width</c> off the two sides together, <c>Height</c> off the bottom
    /// alone, the top being left to the caption. <see cref="Show"/> passes a size straight through as the
    /// OUTER window rect and the shave lands afterwards, so anything sizing itself to fit its own content
    /// has to account for this. Reads the same metrics the handler does, so the two cannot drift, and
    /// rounds UP out of physical units (Show scales back through <c>ToPhysical</c>): under-compensating
    /// clips content, over-compensating costs a spare pixel.
    /// </summary>
    internal static Size NonClientLoss(uint monitorDpi, float uiScale)
    {
        if (monitorDpi == 0)
            monitorDpi = 96;
        if (!(uiScale > 0f))
            uiScale = monitorDpi / 96f;
        int frameX = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXFRAME, monitorDpi);
        int frameY = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CYFRAME, monitorDpi);
        int padding = NativeMethods.GetSystemMetricsForDpi(NativeConstants.SM_CXPADDEDBORDER, monitorDpi);
        return new Size(ToLogicalCeil(2 * (frameX + padding), uiScale), ToLogicalCeil(frameY + padding, uiScale));

        static int ToLogicalCeil(int physical, float scale) => (int)Math.Ceiling(physical / (double)scale);
    }

    /// <summary>
    /// DPI this window's layout has to anticipate, readable before the HWND exists: its own monitor once
    /// shown, else its owner's (an owned window opens on its owner's monitor), else the 96 baseline.
    /// </summary>
    internal uint LayoutDpi
    {
        get
        {
            uint dpi = Handle != IntPtr.Zero ? DpiUtil.WindowDpi(Handle) : 0u;
            if (dpi == 0 && OwnerHandle != IntPtr.Zero)
                dpi = DpiUtil.WindowDpi(OwnerHandle);
            return dpi == 0 ? 96u : dpi;
        }
    }

    private IntPtr HandleNcHitTest(IntPtr lParam)
    {
        int sx = unchecked((short)(long)lParam);
        int sy = unchecked((short)((long)lParam >> 16));
        var pt = new POINT { X = sx, Y = sy };
        NativeMethods.ScreenToClient(Handle, ref pt);
        // The resize border is a frame metric tested in physical pixels; title-bar bounds and
        // hit-testing below live in logical units.
        int cx = ToLogical(pt.X),
            cy = ToLogical(pt.Y);

        NativeMethods.GetClientRect(Handle, out var physRect);

        // Resize borders: only meaningful when the window is restorable AND resizable.
        if (CanResize && !_isFullScreen && !NativeMethods.IsZoomed(Handle))
        {
            int border = ResizeBorderPhysical(_chrome.ResizeBorderThickness, _monitorScale);
            bool atTop = pt.Y < border;
            bool atBottom = pt.Y >= physRect.Height - border;
            bool atLeft = pt.X < border;
            bool atRight = pt.X >= physRect.Width - border;
            if (atTop && atLeft)
                return (IntPtr)NativeConstants.HTTOPLEFT;
            if (atTop && atRight)
                return (IntPtr)NativeConstants.HTTOPRIGHT;
            if (atBottom && atLeft)
                return (IntPtr)NativeConstants.HTBOTTOMLEFT;
            if (atBottom && atRight)
                return (IntPtr)NativeConstants.HTBOTTOMRIGHT;
            if (atTop)
                return (IntPtr)NativeConstants.HTTOP;
            if (atBottom)
                return (IntPtr)NativeConstants.HTBOTTOM;
            if (atLeft)
                return (IntPtr)NativeConstants.HTLEFT;
            if (atRight)
                return (IntPtr)NativeConstants.HTRIGHT;
        }

        // System buttons (Aero Snap requires returning HTMAXBUTTON on hover).
        if (_titleBar is { Visible: true } bar)
        {
            int sysHit = bar.HitTestSystemButton(cx, cy);
            if (sysHit != NativeConstants.HTNOWHERE)
                return (IntPtr)sysHit;

            // Inside the title bar strip: default to drag region (HTCAPTION).
            // Only return HTCLIENT when an *interactive* descendant sits under
            // the cursor — decorative children like a BrandLogo or an empty
            // Content panel let the click through to drag the window.
            if (cy >= 0 && cy < bar.Height)
            {
                var hit = HitTestEngine.HitTest(this, cx, cy);
                if (!IsInteractiveInChrome(hit, bar))
                    return (IntPtr)NativeConstants.HTCAPTION;
            }
        }

        return (IntPtr)NativeConstants.HTCLIENT;
    }

    /// <summary>
    /// True when <paramref name="hit"/> (or any ancestor up to the title bar)
    /// is interactive — i.e. should receive the click instead of dragging the
    /// window. The heuristic: a control is interactive when it can take focus,
    /// when it advertises a non-default cursor (Hand, IBeam, etc.), or when
    /// the consumer has explicitly opted in via
    /// <see cref="Control.IsTitleBarInteractive"/>.
    /// </summary>
    private static bool IsInteractiveInChrome(Control? hit, WindowTitleBar bar)
    {
        if (hit is null)
            return false;
        if (ReferenceEquals(hit, bar))
            return false;
        if (hit is SystemCaptionButton)
            return false;

        Control? c = hit;
        while (c is not null && !ReferenceEquals(c, bar))
        {
            if (c.IsTitleBarInteractive)
                return true;
            if (c.Focusable)
                return true;
            if (c.Cursor != CursorType.Arrow)
                return true;
            c = c.Parent;
        }
        return false;
    }

    // Ask the OS to post a single WM_MOUSELEAVE when the pointer next leaves the client area, so the
    // retained hover state clears even when the cursor exits the window or moves onto an on-screen native
    // child (which steals WM_MOUSEMOVE). Without this, the last-hovered control stays visually hovered.
    private void EnsureClientMouseTracking()
    {
        if (_trackingMouse || Handle == IntPtr.Zero || !TracksMouseLeave)
            return;
        var tme = new TRACKMOUSEEVENT
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<TRACKMOUSEEVENT>(),
            dwFlags = NativeConstants.TME_LEAVE,
            hwndTrack = Handle,
            dwHoverTime = 0,
        };
        NativeMethods.TrackMouseEvent(ref tme);
        _trackingMouse = true;
    }

    private void HandleNcMouseMove(nint wParam)
    {
        if (_titleBar is null)
            return;
        // The pointer is over the non-client area (caption or a system button), so
        // release any retained client hover (e.g. a title-bar button) — otherwise
        // it stays visually hovered while the pointer is elsewhere. This fires only
        // for genuine NC points; the HTCLIENT switcher gets WM_MOUSEMOVE instead.
        _inputRouter?.HandleMouseLeave();
        if (!_trackingNcMouse)
        {
            var tme = new TRACKMOUSEEVENT
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<TRACKMOUSEEVENT>(),
                dwFlags = NativeConstants.TME_LEAVE | NativeConstants.TME_NONCLIENT,
                hwndTrack = Handle,
                dwHoverTime = 0,
            };
            NativeMethods.TrackMouseEvent(ref tme);
            _trackingNcMouse = true;
        }

        int hit = (int)wParam;
        _titleBar.SetHoveredFromHitCode(hit);
    }

    private void HandleNcMouseLeave()
    {
        _trackingNcMouse = false;
        _titleBar?.ClearNcHover();
        _titleBar?.ClearNcPress();
        _pressedNcButton = NativeConstants.HTNOWHERE;
    }

    /// <summary>
    /// Outcome of <see cref="ResolveCursorTarget"/>: at most one of <see cref="CustomHandle"/>
    /// (an owned HCURSOR from <see cref="Controls.CustomCursor"/>) or <see cref="StockId"/> (an
    /// <c>IDC_*</c> resource id, where <c>0</c> is the suppress sentinel) is set. FX-08.
    /// </summary>
    internal readonly record struct CursorTarget(IntPtr? CustomHandle, int? StockId)
    {
        internal static readonly CursorTarget None = new(null, null);
    }

    /// <summary>
    /// Resolves the WM_SETCURSOR outcome for a hit-test code, giving the hovered control's
    /// <see cref="Controls.CustomCursor"/> priority over its <see cref="CursorType"/> when the hit
    /// is in the client area. Pure, so it is unit-testable without an HWND. FX-08.
    /// </summary>
    internal static CursorTarget ResolveCursorTarget(
        int hitTestCode,
        bool hasTitleBar,
        CursorType hoveredCursor,
        IntPtr? hoveredCustomHandle
    )
    {
        if (hitTestCode == NativeConstants.HTCLIENT && hoveredCustomHandle is { } handle && handle != IntPtr.Zero)
            return new CursorTarget(handle, null);
        var stockId = ResolveSetCursorId(hitTestCode, hasTitleBar, hoveredCursor);
        return stockId is { } id ? new CursorTarget(null, id) : CursorTarget.None;
    }

    /// <summary>
    /// Cursor id for a <c>WM_SETCURSOR</c> hit-test code, or <c>null</c> to defer
    /// to the OS default (arrow on the caption, resize arrows on the borders).
    /// Caption buttons use the hand cursor for consistency with other clickable
    /// title-bar elements; the client area honors the hovered control's cursor.
    /// Pure, so it is unit-testable without an HWND.
    /// </summary>
    internal static int? ResolveSetCursorId(int hitTestCode, bool hasTitleBar, CursorType hoveredCursor)
    {
        if (hasTitleBar && hitTestCode is NativeConstants.HTMINBUTTON or NativeConstants.HTMAXBUTTON or NativeConstants.HTCLOSE)
            return NativeConstants.IDC_HAND;
        if (hitTestCode == NativeConstants.HTCLIENT && hoveredCursor == CursorType.None)
            return 0; // suppress: SetCursor(NULL) in the WM_SETCURSOR path
        if (hitTestCode == NativeConstants.HTCLIENT && hoveredCursor != CursorType.Arrow)
            return MapCursorId(hoveredCursor);
        return null;
    }

    /// <summary>
    /// Show <paramref name="cursor"/> now. A cross-control drag holds the capture, and Windows sends no
    /// WM_SETCURSOR to a capturing window, so the drag session sets its cursor on every move.
    /// </summary>
    internal void ApplyDragCursor(CursorType cursor) => SetCursorHandle(StockCursorHandle(MapCursorId(cursor)));

    /// <summary>
    /// The Win32 cursor id for a <see cref="CursorType"/>. Every host that sets the system cursor
    /// from a control's <see cref="CursorType"/> calls into this one switch, so a cursor added here
    /// is available everywhere at once instead of needing a matching edit in each host.
    /// </summary>
    internal static int MapCursorId(CursorType cursor) =>
        cursor switch
        {
            CursorType.Hand => NativeConstants.IDC_HAND,
            CursorType.IBeam => NativeConstants.IDC_IBEAM,
            CursorType.Cross => NativeConstants.IDC_CROSS,
            CursorType.SizeWE => NativeConstants.IDC_SIZEWE,
            CursorType.SizeNS => NativeConstants.IDC_SIZENS,
            CursorType.SizeAll => NativeConstants.IDC_SIZEALL,
            CursorType.Wait => NativeConstants.IDC_WAIT,
            CursorType.SizeNWSE => NativeConstants.IDC_SIZENWSE,
            CursorType.SizeNESW => NativeConstants.IDC_SIZENESW,
            CursorType.No => NativeConstants.IDC_NO,
            CursorType.Help => NativeConstants.IDC_HELP,
            _ => NativeConstants.IDC_ARROW,
        };

    /// <summary>
    /// Re-run the client-area cursor resolution for the control holding the mouse capture and apply
    /// it now. Windows sends WM_SETCURSOR only for mouse messages delivered without capture, so a
    /// cursor a control writes mid-gesture would otherwise wait for the release. A no-op without
    /// capture: the next mouse message applies the property through the normal path, and outside a
    /// gesture the pointer may be over a border or another window where our cursor does not belong.
    /// </summary>
    internal void RefreshCursor()
    {
        if (_inputRouter?.CapturedControl is not { } captured)
            return;
        ApplyClientCursor(captured);
    }

    /// <summary>
    /// Applies <paramref name="control"/>'s cursor now, for <see cref="Control.ApplyCursorNow"/>. Under a capture
    /// only the capturing control applies, as in <see cref="RefreshCursor()"/>. With no capture the control must
    /// be the hovered one with the pointer inside the client area: the router clears its hovered control on
    /// WM_MOUSELEAVE, so the pair keeps the cursor off borders, other windows and the desktop.
    /// </summary>
    internal void RefreshCursor(Control control)
    {
        if (_inputRouter is not { } router)
            return;
        if (router.CapturedControl is { } captured)
        {
            if (ReferenceEquals(captured, control))
                ApplyClientCursor(captured);
            return;
        }
        if (ReferenceEquals(router.HoveredControl, control) && PointerInClient())
            ApplyClientCursor(control);
    }

    /// <summary>Replaces the real pointer position test, which needs an HWND.</summary>
    internal Func<bool>? PointerInClientForTest { get; set; }

    private bool PointerInClient()
    {
        if (PointerInClientForTest is { } probe)
            return probe();
        if (Handle == IntPtr.Zero || !InputState.GetCursorPos(out var point))
            return false;
        if (!NativeMethods.ScreenToClient(Handle, ref point) || !NativeMethods.GetClientRect(Handle, out var client))
            return false;
        return point.X >= client.Left && point.X < client.Right && point.Y >= client.Top && point.Y < client.Bottom;
    }

    private void ApplyClientCursor(Control control)
    {
        var resolution = ResolveCursorTarget(
            NativeConstants.HTCLIENT,
            _titleBar is not null,
            control.Cursor,
            control.CustomCursor?.Handle
        );

        // Arrow resolves to "defer to the OS"; nothing runs after this, so load it.
        SetCursorHandle(resolution.CustomHandle ?? StockCursorHandle(resolution.StockId ?? NativeConstants.IDC_ARROW));
    }

    /// <summary>The shared HCURSOR for an <c>IDC_*</c> id. <c>0</c> is the <see cref="CursorType.None"/> suppress sentinel and yields a null cursor.</summary>
    internal static IntPtr StockCursorHandle(int stockId) =>
        stockId == 0 ? IntPtr.Zero : NativeMethods.LoadCursorW(IntPtr.Zero, (IntPtr)stockId);

    private void SetCursorHandle(IntPtr handle)
    {
        if (SetCursorForTest is { } record)
            record(handle);
        else
            NativeMethods.SetCursor(handle);
    }

    private IntPtr HandleNcLButtonDown(nint wParam, IntPtr lParam)
    {
        InputRouter?.DisarmAlt();
        if (_titleBar is null)
            return NativeMethods.DefWindowProcW(Handle, NativeConstants.WM_NCLBUTTONDOWN, wParam, lParam);
        int hit = (int)wParam;
        var btn = _titleBar.FindButtonByHitCode(hit);
        if (btn is not null)
        {
            _pressedNcButton = hit;
            btn.NcPressed = true;
            return IntPtr.Zero;
        }
        return NativeMethods.DefWindowProcW(Handle, NativeConstants.WM_NCLBUTTONDOWN, wParam, lParam);
    }

    private IntPtr HandleNcLButtonUp(nint wParam)
    {
        if (_titleBar is null)
            return (IntPtr)0;
        int hit = (int)wParam;
        int previouslyPressed = _pressedNcButton;
        _titleBar.ClearNcPress();
        _pressedNcButton = NativeConstants.HTNOWHERE;
        if (previouslyPressed != hit)
            return IntPtr.Zero;

        switch (hit)
        {
            case NativeConstants.HTMINBUTTON:
                Minimize();
                return IntPtr.Zero;
            case NativeConstants.HTMAXBUTTON:
                ToggleMaximize();
                return IntPtr.Zero;
            case NativeConstants.HTCLOSE:
                // Ask, like every other close the user asks for. Close() pre-approves, so the
                // WM_CLOSE gate below would never raise Closing — which this type's own contract
                // promises it does for the caption X.
                RequestClose();
                return IntPtr.Zero;
        }
        return IntPtr.Zero;
    }

    private IntPtr HandleNcRButtonUp(IntPtr lParam)
    {
        // Show the system menu (Restore / Move / Size / Min / Max / Close) at the cursor.
        int sx = unchecked((short)(long)lParam);
        int sy = unchecked((short)((long)lParam >> 16));
        return NativeMethods.DefWindowProcW(
            Handle,
            NativeConstants.WM_NCRBUTTONUP,
            (IntPtr)NativeConstants.HTCAPTION,
            (IntPtr)(((sy & 0xFFFF) << 16) | (sx & 0xFFFF))
        );
    }

    // A hidden window is in the list too: without our handler DefWindowProc caps it at the screen size.
    internal bool HandlesMinMaxInfo =>
        _titleBar is not null || MinWidth > 0 || MinHeight > 0 || ShowMode == WindowShowMode.Hidden;

    /// <summary>The largest size the window may take: the work area, except that a hidden window (an offscreen
    /// capture, never seen) keeps its requested size on a desktop smaller than it.</summary>
    internal static (int Width, int Height) MaxTrackSize(
        int workWidth,
        int workHeight,
        int requestedWidth,
        int requestedHeight,
        bool hidden
    ) => hidden ? (Math.Max(workWidth, requestedWidth), Math.Max(workHeight, requestedHeight)) : (workWidth, workHeight);

    /// <summary>
    /// Constrain the maximized rectangle to the current monitor's work area
    /// so the title bar isn't pushed under the taskbar.
    /// </summary>
    private IntPtr HandleGetMinMaxInfo(IntPtr lParam)
    {
        var hMonitor = NativeMethods.MonitorFromPoint(default, NativeConstants.MONITOR_DEFAULTTONEAREST);
        NativeMethods.GetWindowRect(Handle, out var wndRect);
        var pt = new POINT { X = (wndRect.Left + wndRect.Right) / 2, Y = (wndRect.Top + wndRect.Bottom) / 2 };
        hMonitor = NativeMethods.MonitorFromPoint(pt, NativeConstants.MONITOR_DEFAULTTONEAREST);

        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(hMonitor, ref info))
            return NativeMethods.DefWindowProcW(Handle, NativeConstants.WM_GETMINMAXINFO, IntPtr.Zero, lParam);

        unsafe
        {
            var mmi = (MINMAXINFO*)lParam;
            if (_isFullScreen)
            {
                mmi->ptMaxPosition = new POINT();
                mmi->ptMaxSize = new POINT { X = info.rcMonitor.Width, Y = info.rcMonitor.Height };
                mmi->ptMaxTrackSize = mmi->ptMaxSize;
                return IntPtr.Zero;
            }
            mmi->ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
            mmi->ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
            mmi->ptMaxSize.X = info.rcWork.Width;
            mmi->ptMaxSize.Y = info.rcWork.Height;
            var maxTrack = MaxTrackSize(
                info.rcWork.Width,
                info.rcWork.Height,
                DpiUtil.ToPhysical(Width, SizeScale),
                DpiUtil.ToPhysical(Height, SizeScale),
                ShowMode == WindowShowMode.Hidden
            );
            mmi->ptMaxTrackSize.X = maxTrack.Width;
            mmi->ptMaxTrackSize.Y = maxTrack.Height;
            if (MinWidth > 0)
                mmi->ptMinTrackSize.X = DpiUtil.ToPhysical(MinWidth, SizeScale);
            if (MinHeight > 0)
                mmi->ptMinTrackSize.Y = DpiUtil.ToPhysical(MinHeight, SizeScale);
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// The PROCESS gained or lost the foreground. One statement list shared by the real
    /// <c>WM_ACTIVATEAPP</c> and its test seam, so a test cannot agree with a sequence production
    /// does not run. Popups are process-wide, so this reaches the shared arbiter rather than this
    /// window's own children — and the arbiter self-guards, so the message arriving at each
    /// top-level window in turn dismisses nothing twice.
    /// </summary>
    internal static void NotifyAppActivationChanged(bool active) => PopupCaptureArbiter.Shared.NotifyAppActivationChanged(active);

    /// <summary>
    /// <c>WM_CAPTURECHANGED</c>. <paramref name="lostTo"/> names the window that TOOK the capture.
    /// Two of those are not a loss and must not unwind a drag: this window itself — the router
    /// captures by calling <c>SetCapture</c> on this handle, which delivers the message straight
    /// back — and any live framework popup, since a menu or popover opening during a drag is a
    /// deliberate handoff. Everything else is a real loss, and the captured control has to hear it,
    /// because a control disposed mid-drag can no longer reach the router itself.
    ///
    /// <para>A blanket clear would fire on every legitimate release and every handoff, leaving
    /// NodeGraph drags half-committed — and those write node positions, which in this format is
    /// program order.</para>
    /// </summary>
    internal void NotifyCaptureChanged(IntPtr lostTo)
    {
        InputRouter?.DisarmAlt();
        if (lostTo == Handle)
            return;

        var live = PopupCaptureArbiter.Shared.LivePopups;
        for (int i = 0; i < live.Count; i++)
        {
            if (live[i] == lostTo)
            {
                InputRouter?.NotifyCaptureHandedOff();
                return;
            }
        }

        InputRouter?.HandleCaptureLost();
    }

    private void UpdateActiveState(bool active)
    {
        if (_isActive == active)
            return;
        _isActive = active;
        if (!active)
        {
            InputRouter?.DisarmAlt();
            OnDeactivatedForInput();
        }
        if (_titleBar is not null)
            _titleBar.WindowActive = active;
        else
            // The native caption's DWM text color is resolved from _isActive, so it must be
            // re-pushed on every activation change — Show/theme-change alone leaves it stale.
            ApplyWindowTheme();
        InvalidateVisual();
    }

    private void UpdateDisabledDim(bool dimmed)
    {
        if (_disabledDimmed == dimmed)
            return;
        _disabledDimmed = dimmed;
        InvalidateVisual();
    }

    /// <summary>
    /// WM_NCACTIVATE handling. The OS toggles a window's non-client activation through this message —
    /// including the brief on/off flashes it drives on the topmost modal (and on a disabled owner)
    /// when a user clicks a modal-blocked owner window. Two effects:
    /// (a) mirror the activation flag onto the client-drawn title bar so a custom-frame caption
    /// actually repaints on those flashes (only WM_ACTIVATE updated it before, so an OS flash — which
    /// does NOT send WM_ACTIVATE — repainted nothing); and (b) while this window is a modal-blocked
    /// owner, treat an activation attempt as the blocked click and flash the blocking modal.
    /// </summary>
    private IntPtr HandleNcActivate(IntPtr wParam, IntPtr lParam)
    {
        bool active = wParam != IntPtr.Zero;

        // (a) The client caption follows the non-client activation flag. The setter self-guards on an
        // unchanged value, so a steady state never repaints — no flash-driven repaint loop.
        if (_titleBar is not null)
            _titleBar.WindowActive = active;

        // (b) A blocked owner is disabled; the OS surfaces a click on it as an activation attempt here.
        if (active)
            BlockedInteractionHandler?.Invoke();

        // A custom-frame window has calc'd the OS caption away (WM_NCCALCSIZE), so pass lParam = -1 to
        // suppress DefWindowProc's now-invisible caption repaint while keeping its return value and the
        // frame painted. A native-caption window falls through to normal default processing so its real
        // caption still paints active/inactive.
        if (_titleBar is not null)
            return NativeMethods.DefWindowProcW(Handle, NativeConstants.WM_NCACTIVATE, wParam, new IntPtr(-1));
        return base.HandleMessage(NativeConstants.WM_NCACTIVATE, wParam, lParam);
    }

    /// <summary>
    /// Maps a <c>WM_SIZE</c> <c>wParam</c> to a show state, or null when the message carries no
    /// statement about THIS window (<c>SIZE_MAXHIDE</c>/<c>SIZE_MAXSHOW</c>, which are broadcast to
    /// siblings of the window that actually changed).
    /// </summary>
    internal static WindowState? ClassifySizeState(IntPtr wParam) =>
        (long)wParam switch
        {
            NativeConstants.SIZE_RESTORED => WindowState.Normal,
            NativeConstants.SIZE_MINIMIZED => WindowState.Minimized,
            NativeConstants.SIZE_MAXIMIZED => WindowState.Maximized,
            _ => null,
        };

    private void RaiseMoved(int screenX, int screenY)
    {
        if (screenX == _lastMovedX && screenY == _lastMovedY)
            return;
        _lastMovedX = screenX;
        _lastMovedY = screenY;
        Moved?.Invoke(screenX, screenY);
    }

    private void RaiseSizeNotifications(IntPtr wParam, int physicalWidth, int physicalHeight)
    {
        var state = ClassifySizeState(wParam);
        if (state is { } resolved && resolved != State)
        {
            State = resolved;
            StateChanged?.Invoke(resolved);
        }

        // A minimize reports a 0x0 client area; publishing that would overwrite the last real extent
        // with a size no consumer can use.
        if (state == WindowState.Minimized)
            return;

        int width = ToLogical(physicalWidth),
            height = ToLogical(physicalHeight);
        if (width == _lastResizedWidth && height == _lastResizedHeight)
            return;
        _lastResizedWidth = width;
        _lastResizedHeight = height;
        Resized?.Invoke(width, height);
    }

    private void RequestActivationForward(bool minimized)
    {
        if (
            BlockingDialog is not null
            && ModalForwarding.Target(this, minimized, IsEnabledWindow, NativeMethods.IsWindow) is not null
        )
            NativeMethods.PostMessage(Handle, WM_FORWARD_ACTIVATION, IntPtr.Zero, IntPtr.Zero);
    }

    private static bool IsEnabledWindow(Window window) =>
        window.Handle != IntPtr.Zero && NativeMethods.IsWindowEnabled(window.Handle);

    internal bool IsDisabledDimmed => _disabledDimmed;

    internal void SetDisabledDimForTest(bool dimmed) => _disabledDimmed = dimmed;

    /// <summary>Test seam — overrides <see cref="IsMinimized"/> without a real HWND, so the
    /// disabled-backdrop-blur minimised-skip branch can be exercised on a bare <see cref="Window"/>
    /// (Handle stays <see cref="IntPtr.Zero"/> otherwise, making IsIconic unreachable).</summary>
    internal void SetMinimizedForTest(bool minimized) => _minimizedOverrideForTest = minimized;

    internal IntPtr HandleGetMinMaxInfoForTest(IntPtr lParam) => HandleGetMinMaxInfo(lParam);

    /// <summary>Test seam — drives one window message on a Window with no HWND, for the arms that
    /// only touch managed state (the move/size loop bracket).</summary>
    internal IntPtr HandleMessageForTest(uint msg, IntPtr wParam, IntPtr lParam) => HandleMessage(msg, wParam, lParam);

    /// <summary>Test seam — wires an <see cref="InputRouter"/> without a real HWND's
    /// <c>OnHandleCreated</c>, so keyboard-bubbling tests can drive a Window's routing directly.</summary>
    internal void SetInputRouterForTest(InputRouter router) => _inputRouter = router;

    /// <summary>
    /// Host-test seam: gives a window that was never shown the input routing <see cref="Show"/> creates, so
    /// <see cref="SetFocus"/>, <see cref="FocusedControl"/> and <see cref="MoveFocusForHostTest"/> work without an
    /// HWND. It also marks the content retained-mode, as creating the handle does. Never creates an HWND; a second
    /// call does nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">The window has a handle.</exception>
    public void AttachInputForHostTest()
    {
        if (Handle != IntPtr.Zero)
            throw new InvalidOperationException("AttachInputForHostTest is for a window that was never shown.");
        if (_inputRouter is not null)
            return;
        OwnerWindow = this;
        PropagateRetainedMode();
        _inputRouter = new InputRouter(this);
    }

    /// <summary>
    /// Host-test seam: the counterpart of a shown window's resize for a window that was never shown. It arranges the
    /// title bar and body (or an assigned <c>Layout</c>) in a client area of
    /// <paramref name="width"/> by <paramref name="height"/> logical pixels exactly as a shown window does, marks the
    /// content retained-mode as <see cref="AttachInputForHostTest"/> does, then runs every descendant container's layout
    /// pass, innermost first. Never creates an HWND.
    /// </summary>
    /// <exception cref="InvalidOperationException">The window has a handle.</exception>
    public void ArrangeForHostTest(int width, int height)
    {
        if (Handle != IntPtr.Zero)
            throw new InvalidOperationException("ArrangeForHostTest is for a window that was never shown.");
        OwnerWindow = this;
        PropagateRetainedMode();
        ArrangeClientArea(width, height);
        foreach (var child in Children)
            LayOutInnermostFirst(child);
    }

    private static void LayOutInnermostFirst(Control control)
    {
        if (control is not ContainerControl container)
            return;
        foreach (var child in container.Children)
            LayOutInnermostFirst(child);
        container.PerformLayout();
    }

    /// <summary>A Tab stop <see cref="MoveFocusForHostTest"/> reached, and whether it keeps the key itself.</summary>
    public readonly record struct FocusStopForHostTest(Control Control, bool KeepsTab);

    /// <summary>
    /// Host-test seam for a Tab (or, with <paramref name="reverse"/>, Shift+Tab) press: moves focus to the next stop
    /// in Tab order with its focus ring, as the key does, and returns it. It does not hand the key to a focused
    /// control that keeps Tab; <see cref="FocusStopForHostTest.KeepsTab"/> reports that instead. Returns null, and
    /// changes nothing, when the window has no stop. Never creates an HWND.
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="AttachInputForHostTest"/> was not called.</exception>
    public FocusStopForHostTest? MoveFocusForHostTest(bool reverse = false)
    {
        var router = _inputRouter ?? throw new InvalidOperationException("Call AttachInputForHostTest first.");
        if (router.MoveFocusInTabOrder(reverse) is not { } stop)
            return null;
        return new FocusStopForHostTest(stop, reverse ? stop.WantsShiftTabKey : stop.WantsTabKey);
    }

    /// <summary>lParam bit 30 of a key message: the key was already down, i.e. an auto-repeat (or any release).</summary>
    internal static bool IsKeyRepeat(IntPtr lParam) => ((long)lParam & (1L << 30)) != 0;

    /// <summary>
    /// Keeps a key message as <see cref="LastKeyMessage"/>, and tells the hovered control and its ancestors that a modifier
    /// key changed, before the key is routed and whatever has focus. Alt reaches here as WM_SYSKEYDOWN while the app is
    /// active, so no keyboard hook is needed. A focused TextBox's EDIT receives its keys itself and calls this from its
    /// subclass.
    /// </summary>
    internal void NoteModifierKey(uint msg, int vk, IntPtr lParam)
    {
        if (KeyDirection(msg) is not null)
            LastKeyMessage = (vk, lParam);
        if (IsModifierTransition(msg, vk, lParam))
            DeliverModifierKeysChanged(_inputRouter?.HoveredControl);
    }

    /// <summary>True for the message of a key going down, false for one coming up, null for any other message.</summary>
    internal static bool? KeyDirection(uint msg) =>
        msg switch
        {
            NativeConstants.WM_KEYDOWN or NativeConstants.WM_SYSKEYDOWN => true,
            NativeConstants.WM_KEYUP or NativeConstants.WM_SYSKEYUP => false,
            _ => null,
        };

    internal static bool IsModifierTransition(uint msg, int vk, IntPtr lParam)
    {
        if (KeyDirection(msg) is not { } down)
            return false;
        // VK_SHIFT, VK_CONTROL, VK_MENU and their left/right codes.
        if (vk is not (0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5))
            return false;
        return !(down && IsKeyRepeat(lParam));
    }

    internal static void DeliverModifierKeysChanged(Control? hovered)
    {
        for (var control = hovered; control is not null; control = control.Parent)
            control.OnModifierKeysChanged();
    }

    /// <summary>Test seam — receives the HCURSOR a cursor apply would hand to <c>SetCursor</c>, on a Window with no HWND.</summary>
    internal Action<IntPtr>? SetCursorForTest { get; set; }

    /// <summary>Test seam — wires a <see cref="FrameScheduler"/> without a real HWND's <c>Show()</c>,
    /// so animation-tempo tests can drive <c>Transition.Tick</c> deterministically.</summary>
    internal void SetFrameSchedulerForTest(FrameScheduler scheduler) => FrameScheduler = scheduler;

    /// <summary>Test seam — runs the handle-created walk without a real HWND, so the retained-mode
    /// marking that keeps pre-<c>Show()</c> children from acquiring their own HWNDs can be verified.</summary>
    internal void SimulateHandleCreatedForTest() => OnHandleCreated();

    /// <summary>Test seam — <c>Show()</c> is the only thing that takes the theme and motion
    /// subscriptions, and the suite never realizes an HWND, so nothing else can put a window into the
    /// subscribed state a vetoed close has to leave intact.</summary>
    internal void SubscribeToAmbientChangesForTest() => SubscribeToAmbientChanges();

    /// <summary>Test seam — counts this window as on screen for <see cref="Graphics.OffscreenRenderScope.IsShownTree"/>
    /// without a real HWND.</summary>
    internal void MarkShownForTest() => IsMarkedShownForTest = true;

    internal bool IsMarkedShownForTest { get; private set; }

    /// <summary>The DWM corner-preference value last resolved from <see cref="ThemeTokens.RadiusAxis"/> and pushed at <c>Handle</c>.</summary>
    internal int PushedCornerPreferenceForTest => _pushedCornerPreference;

    /// <summary>
    /// Count of <see cref="ApplyWindowTheme"/> calls that resolved a corner preference — the resolved
    /// VALUE alone can't tell a test whether a re-theme genuinely re-ran the resolution or is just
    /// reading a stale earlier result, since an unrelated axis change (e.g. light/dark) resolves to the
    /// same corner preference both times. This counter is what makes that distinction observable.
    /// </summary>
    internal int CornerPreferencePushCountForTest => _cornerPreferencePushCount;

    // ── Retained-mode paint ──

    /// <summary>
    /// Stage timing for this window's paint. Off by default: set <see cref="PaintTimingSource.Enabled"/> and
    /// subscribe to <see cref="PaintTimingSource.Completed"/> to receive one record per Direct2D paint.
    /// </summary>
    public PaintTimingSource PaintTiming { get; } = new();

    private void HandleRetainedPaint()
    {
        FlushPendingLayoutBeforePaint();
        PaintTiming.Begin();

        // BeginPaint consumes the system update region. Sample it first, only
        // for separated invalidations on a target with retained pixels.
        var region = MaySplitPaint(
            _checkSparseUpdate,
            _pendingWholeWindow,
            LastPaintDrewBlur,
            _d2dManager is { ContentValid: true },
            PartialRepaint.Enabled
        )
            ? UpdateRegion.ReadWindow(Handle)
            : default;
        NativeMethods.BeginPaint(Handle, out var ps);
        NativeMethods.GetClientRect(Handle, out var clientRect);
        PaintTiming.Mark(PaintStage.BeginPaint);
        // Logical dimensions: the render target's DPI maps them back to physical pixels.
        int w = ToLogical(clientRect.Width),
            h = ToLogical(clientRect.Height);

        var (_, pendingWhole) = TakePendingInvalidation();
        bool timed = false;
        bool drawn = false;
        bool isPartial = false;

        if (w > 0 && h > 0 && _d2dManager is not null && _d2dManager.IsCreated && _d2dContext is not null)
        {
            var kind = DecidePaint(pendingWhole, _d2dManager.ContentValid, ps.rcPaint, clientRect.Width, clientRect.Height);
            if (kind == PaintKind.None)
            {
                NativeMethods.EndPaint(Handle, in ps);
                return;
            }

            drawn = true;
            timed = _frameTimed is not null;
            bool split = SplitsPaint(pendingWhole, _d2dManager.ContentValid, region, ps.rcPaint);
            isPartial = split || kind == PaintKind.Partial;
            var rt = _d2dManager.RenderTarget;
            if (timed)
                FrameTimer.BeginPaint();
            rt.BeginDraw();
            _d2dContext.BeginFrame();
            using (Graphics.OffscreenRenderScope.Suspend())
            {
                if (split)
                    RenderSeparatedRegions(_d2dContext, w, h, region, _dpiScale);
                else if (kind == PaintKind.Whole)
                    RenderFrame(_d2dContext, w, h, null, null, WholePaintCauseOf(pendingWhole, _d2dManager.ContentValid));
                else
                    RenderFrame(_d2dContext, w, h, PaintClipDip(ps.rcPaint, _dpiScale), CullSeedOf(ps.rcPaint, _dpiScale), null);
            }

            PaintTiming.Mark(PaintStage.Render);
            if (timed)
                FrameTimer.EndPaint();
            int hr = rt.EndDraw(out _, out _);
            PaintTiming.Mark(PaintStage.EndDraw);
            if (timed)
                FrameTimer.EndPresent();
            _d2dManager.ContentValid = ContentValidAfter(_d2dManager.ContentValid, D2DErrors.RenderFailed(hr), isPartial);

            if (D2DRenderTargetManager.CheckDeviceLost(hr))
            {
                _d2dContext.Dispose();
                _d2dManager.Recreate();
                _d2dContext = new Direct2DDrawingContext(_d2dManager.RenderTarget, _d2dManager.DeviceContext, _d2dManager);
                InvalidateVisual();
            }
        }
        NativeMethods.EndPaint(Handle, in ps);
        PaintTiming.Mark(PaintStage.EndPaint);
        // After EndPaint, so a handler that throws leaves no update region unvalidated.
        if (timed)
            ReportFrame(isPartial);
        if (drawn)
            PaintTiming.Complete();
    }

    private void ReportFrame(bool isPartial)
    {
        var timings = FrameTimer.CompleteFrame(isPartial);
        _frameTimed?.Invoke(timings);
    }

    /// <summary>
    /// The paint-entry flush: lays this window out now when it awaits a pending host layout, so the
    /// invalidations that pass makes belong to the paint about to read the update region.
    /// </summary>
    internal void FlushPendingLayoutBeforePaint() => PendingHostLayout.FlushFor(this);

    internal void TimeFrameForTest(bool isPartial)
    {
        if (_frameTimed is null)
            return;
        FrameTimer.BeginPaint();
        FrameTimer.EndPaint();
        FrameTimer.EndPresent();
        ReportFrame(isPartial);
    }

    internal sealed class PaintCountersForTest
    {
        public int PartialPaints { get; internal set; }
        public int WholePaints { get; internal set; }
        public Dictionary<string, int> WholePaintsByCause { get; } = [];
        public int BlurEscalations { get; internal set; }
        public int CulledNodes { get; internal set; }
        public long PaintedArea { get; internal set; }
        public long ClientArea { get; internal set; }
    }

    internal PaintCountersForTest PaintCounters { get; } = new();

    /// <summary>
    /// The last whole paint drew a backdrop blur. A blur samples pixels outside its own box, so while
    /// one is on screen no dirty rectangle can bound what a change affects.
    /// </summary>
    internal bool LastPaintDrewBlur { get; private set; }

    internal static string WholePaintCauseOf(bool pendingWhole, bool contentValid) =>
        pendingWhole ? "pending"
        : !contentValid ? "content-invalid"
        : "covers-client";

    /// <summary>
    /// One frame of the visual tree. A partial frame clips to <paramref name="clipDip"/> with aliased
    /// edges, so the retained pixels just outside it are never half-blended with the redraw.
    /// </summary>
    private void RenderFrame(IDrawingContext ctx, int w, int h, RectangleF? clipDip, Rectangle? cullSeed, string? wholeCause)
    {
        int blursBefore = ctx.BackdropBlurCount;
        if (clipDip is { } clip)
            ctx.SetClip(clip.X, clip.Y, clip.Width, clip.Height, aliased: true);
        ctx.Clear(_chrome.ResolveBackground(Tokens));
        PaintTiming.Mark(PaintStage.Clear);

        // Optional gradient wash painted under the visual tree when the
        // BackgroundStyle axis is set to Gradient — accent-tinted top
        // fading into the surface base, matching the web template's
        // <c>data-background-style="gradient"</c> body treatment.
        if (Tokens.BackgroundStyle == BackgroundStyle.Gradient)
            PaintGradientBackdrop(ctx, w, h);

        VisualTreeRenderer.Render(this, ctx, w, h, cullSeed);
        _inputRouter?.PaintKeyboardPointer(ctx, w, h);
        bool drewBlur = ctx.BackdropBlurCount > blursBefore;
        PaintCounters.CulledNodes += VisualTreeRenderer.CulledNodeCountForTest;
        PaintCounters.ClientArea = (long)w * h;

        if (clipDip is not { } partial)
        {
            LastPaintDrewBlur = drewBlur;
            PaintCounters.WholePaints++;
            string cause = wholeCause ?? "pending";
            PaintCounters.WholePaintsByCause[cause] = PaintCounters.WholePaintsByCause.GetValueOrDefault(cause) + 1;
            PaintCounters.PaintedArea += (long)w * h;
            return;
        }

        PaintCounters.PartialPaints++;
        if (cullSeed is { } seed)
            PaintCounters.PaintedArea += (long)seed.Width * seed.Height;
        // Stroked inside the clip: outside it the outline would land on retained pixels that no later
        // partial paint covers, and stay on screen.
        if (PartialRepaint.OutlineDirty)
            ctx.DrawRectangle(partial.X, partial.Y, partial.Width, partial.Height, Tokens.Primary.Base, 2f);
        ctx.ResetClip();

        if (drewBlur)
        {
            PaintCounters.BlurEscalations++;
            InvalidateVisual();
        }
    }

    // Two disjoint aliased clips share the same BeginDraw/EndDraw pair.
    internal void RenderSeparatedRegions(IDrawingContext ctx, int w, int h, UpdateRegion region, float scale)
    {
        RenderFrame(ctx, w, h, PaintClipDip(region.First, scale), CullSeedOf(region.First, scale), null);
        RenderFrame(ctx, w, h, PaintClipDip(region.Second, scale), CullSeedOf(region.Second, scale), null);
    }

    internal void RenderRegionForTest(IDrawingContext context, int width, int height, Rectangle? dirty) =>
        RenderFrame(
            context,
            width,
            height,
            dirty is { } d ? new RectangleF(d.X, d.Y, d.Width, d.Height) : null,
            dirty,
            "pending"
        );

    /// <summary>
    /// Whether a paint may read the system update region, to repaint two separated rectangles in
    /// place of their bounding box: only after separated invalidations, with no request for the
    /// whole window, no backdrop blur in the last paint (it samples pixels outside the rectangles)
    /// and a target that still holds the last frame.
    /// </summary>
    internal static bool MaySplitPaint(
        bool separatedInvalidations,
        bool pendingWhole,
        bool lastPaintDrewBlur,
        bool contentValid,
        bool partialRepaint
    ) => separatedInvalidations && !pendingWhole && !lastPaintDrewBlur && contentValid && partialRepaint;

    /// <summary>Whether this paint repaints the two rectangles of <paramref name="region"/> and nothing between them.</summary>
    internal static bool SplitsPaint(bool pendingWhole, bool contentValid, UpdateRegion region, RECT rcPaint) =>
        !pendingWhole && contentValid && region.CanSplit(rcPaint);

    /// <summary>
    /// Whether the target holds a complete frame after a paint: a failed draw loses it, a whole paint
    /// gains it, and a partial paint leaves it as it was.
    /// </summary>
    internal static bool ContentValidAfter(bool before, bool renderFailed, bool partial) => !renderFailed && (before || !partial);

    internal static PaintKind DecidePaint(
        bool pendingWhole,
        bool contentValid,
        RECT rcPaint,
        int clientPhysicalWidth,
        int clientPhysicalHeight
    )
    {
        bool empty = rcPaint.Right <= rcPaint.Left || rcPaint.Bottom <= rcPaint.Top;
        if (empty && !pendingWhole)
            return PaintKind.None;
        if (pendingWhole || !contentValid)
            return PaintKind.Whole;
        bool coversClient =
            rcPaint.Left <= 0
            && rcPaint.Top <= 0
            && rcPaint.Right >= clientPhysicalWidth
            && rcPaint.Bottom >= clientPhysicalHeight;
        return coversClient ? PaintKind.Whole : PaintKind.Partial;
    }

    internal static RectangleF PaintClipDip(RECT rcPaint, float scale) =>
        new(
            rcPaint.Left / scale,
            rcPaint.Top / scale,
            (rcPaint.Right - rcPaint.Left) / scale,
            (rcPaint.Bottom - rcPaint.Top) / scale
        );

    internal static Rectangle CullSeedOf(RECT rcPaint, float scale)
    {
        int left = (int)MathF.Floor(rcPaint.Left / scale);
        int top = (int)MathF.Floor(rcPaint.Top / scale);
        int right = (int)MathF.Ceiling(rcPaint.Right / scale);
        int bottom = (int)MathF.Ceiling(rcPaint.Bottom / scale);
        return new Rectangle(left, top, right - left, bottom - top);
    }

    /// <summary>Output pixels for a capture: the logical client size times the applied zoom. The monitor scale
    /// stays out, so a capture depends on zoom only.</summary>
    internal static (int Width, int Height) CapturePixelSize(int logicalWidth, int logicalHeight, float zoom) =>
        ((int)MathF.Round(logicalWidth * zoom), (int)MathF.Round(logicalHeight * zoom));

    /// <summary>
    /// Render the current visual tree to an offscreen 32-bpp top-down DIB and
    /// return its BGRA pixels (4 bytes/pixel, row-major from the top). Renders
    /// via a CPU DC render target, so it is independent of the live window's
    /// GPU/DWM presentation — faithful even in headless/CI/screenshot contexts
    /// where the on-screen surface is unavailable. Native child HWNDs (e.g.
    /// EDIT-based controls) are NOT included, since they paint themselves.
    /// </summary>
    public byte[]? CaptureClient(out int width, out int height)
    {
        width = 0;
        height = 0;
        if (Handle == IntPtr.Zero)
            return null;

        NativeMethods.GetClientRect(Handle, out var rc);
        // Lay out in logical units and rasterize at 96 DPI times the applied zoom, so output is invariant to
        // the monitor scale and byte-identical to a zoom-free capture at zoom 1.0.
        int w = ToLogical(rc.Width),
            h = ToLogical(rc.Height);
        if (w <= 0 || h <= 0)
            return null;
        // A driven window at a scale of its own is drawn as that monitor would show it: what blurs or rounds badly there is seen.
        float scale = DrivenMonitorScale is null ? _appliedZoom : _dpiScale;
        var (pw, ph) = CapturePixelSize(w, h, scale);
        if (pw <= 0 || ph <= 0)
            return null;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = pw,
            biHeight = -ph, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0, // BI_RGB
        };
        IntPtr dib = NativeMethods.CreateDIBSection(memDc, in bmi, 0, out var bits, IntPtr.Zero, 0);
        IntPtr oldObj = NativeMethods.SelectObject(memDc, dib);

        ID2D1DCRenderTarget? dcRt = null;
        Direct2DDrawingContext? ctx = null;
        Graphics.Direct2D.D2DDeviceContextHelper? dcDeviceContext = null;
        byte[]? pixels = null;
        try
        {
            var props = new D2D1_RENDER_TARGET_PROPERTIES
            {
                Type = D2D1_RENDER_TARGET_TYPE.Software,
                PixelFormat = new D2D1_PIXEL_FORMAT
                {
                    Format = DxgiFormat.B8G8R8A8_UNORM,
                    AlphaMode = D2D1_ALPHA_MODE.Premultiplied,
                },
                DpiX = 96f * scale,
                DpiY = 96f * scale,
                Usage = D2D1_RENDER_TARGET_USAGE.None,
                MinLevel = D2D1_FEATURE_LEVEL.Default,
            };
            int hr = D2DFactoryManager.D2DFactory.CreateDCRenderTarget(in props, out dcRt);
            System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);

            var bindRect = new D2D_RECT_L
            {
                Left = 0,
                Top = 0,
                Right = pw,
                Bottom = ph,
            };
            dcRt.BindDC(memDc, in bindRect);

            dcDeviceContext = Graphics.Direct2D.D2DDeviceContextHelper.TryCreate(dcRt);
            // No manager: this render target is released when the call returns, so a retained bitmap
            // allocated against it would outlive its device — ImageSource caches the first one it gets
            // for the source's whole lifetime. Refusing to allocate is what keeps that from happening.
            ctx = new Direct2DDrawingContext(dcRt, dcDeviceContext, renderTargetManager: null);
            dcRt.BeginDraw();
            var bg = D2D1_COLOR_F.FromColor(_chrome.ResolveBackground(Tokens));
            unsafe
            {
                dcRt.Clear((IntPtr)(&bg));
            }
            ctx.BeginFrame();
            if (Tokens.BackgroundStyle == BackgroundStyle.Gradient)
                PaintGradientBackdrop(ctx, w, h);
            using (Graphics.OffscreenRenderScope.Open(this))
            {
                VisualTreeRenderer.Render(this, ctx, w, h);
                _inputRouter?.PaintKeyboardPointer(ctx, w, h);
            }
            int endHr = dcRt.EndDraw(out _, out _);
            if (D2DErrors.RenderFailed(endHr))
                return null;

            pixels = new byte[pw * ph * 4];
            System.Runtime.InteropServices.Marshal.Copy(bits, pixels, 0, pixels.Length);
        }
        finally
        {
            ctx?.Dispose();
            dcDeviceContext?.Dispose();
            ComHelper.Release(ref dcRt);
            NativeMethods.SelectObject(memDc, oldObj);
            NativeMethods.DeleteObject(dib);
            NativeMethods.DeleteDC(memDc);
            _ = NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }

        width = pw;
        height = ph;
        return pixels;
    }

    /// <summary>
    /// Paint a vertical accent-tinted gradient over the body when the
    /// <see cref="BackgroundStyle"/> axis is <see cref="BackgroundStyle.Gradient"/>.
    /// The top stop blends the active accent into the chrome background; the
    /// bottom stop is pure surface base. A second softer band at 40% blends the
    /// same accent at a lower ratio so the wash reads as multi-tone rather than a
    /// flat top-to-bottom fade, approximating the web template's
    /// radial-blob look without needing radial gradient support.
    /// </summary>
    private void PaintGradientBackdrop(IDrawingContext ctx, int w, int h)
    {
        var accent = Tokens.Primary.Base;
        var bg = _chrome.ResolveBackground(Tokens);
        var topTint = BlendColors(accent, bg, 0.22f);
        var midTint = BlendColors(accent, bg, 0.10f);
        var stops = new[] { new GradientStop(0f, topTint), new GradientStop(0.45f, midTint), new GradientStop(1f, bg) };
        var gradient = new LinearGradient(Start: (0.5f, 0f), End: (0.5f, 1f), Stops: stops);
        ctx.FillRoundedRectGradient(0, 0, w, h, default(CornerRadius), gradient);
    }

    /// <summary>
    /// Diagnostic hook: every wheel message after routing has run, carrying the control the pointer
    /// hit (null when it hit nothing) and whether anything consumed the wheel — the router itself or
    /// a scrollable ancestor. Raised for observation only; a handler cannot change the routing that
    /// already happened.
    /// </summary>
    public event Action<Control?, MouseWheelInput, bool>? WheelRouted;

    private void HandleRetainedMouseWheel(uint msg, IntPtr wParam, IntPtr lParam)
    {
        InputRouter?.DisarmAlt();
        // An open menu chain holds the mouse capture and is modal for the wheel, but Windows may deliver the wheel to
        // the focus window, which is this one: hand it to the menu instead of scrolling what lies behind it.
        if (_inputRouter?.TopmostOverlay is MenuPopup menu)
        {
            menu.RouteWheel(
                HighWord(wParam),
                msg == NativeConstants.WM_MOUSEHWHEEL || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0,
                LowWord(lParam),
                HighWord(lParam)
            );
            return;
        }
        int screenX = LowWord(lParam);
        int screenY = HighWord(lParam);
        var pt = new POINT { X = screenX, Y = screenY };
        NativeMethods.ScreenToClient(Handle, ref pt);
        int lx = ToLogical(pt.X),
            ly = ToLogical(pt.Y);
        var target = HitTestEngine.HitTest(this, lx, ly);
        int delta = HighWord(wParam);
        bool horizontal = msg == NativeConstants.WM_MOUSEHWHEEL || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0;

        var mods = KeyModifiers.None;
        if ((LowWord(wParam) & NativeConstants.MK_CONTROL) != 0)
            mods |= KeyModifiers.Ctrl;
        if ((LowWord(wParam) & NativeConstants.MK_SHIFT) != 0)
            mods |= KeyModifiers.Shift;
        if (InputState.IsKeyDown(0x12))
            mods |= KeyModifiers.Alt; // VK_MENU

        var wheelArgs = new MouseWheelInput(delta, horizontal, mods, lx, ly);
        if (WheelRouter.Dispatch(target, in wheelArgs))
        {
            WheelRouted?.Invoke(target, wheelArgs, true);
            _inputRouter?.RefreshHoverAtCursor();
            return;
        }

        var current = target;
        while (current is not null)
        {
            if (current is IScrollable scrollable && scrollable.HandleScroll(delta, horizontal))
            {
                WheelRouted?.Invoke(target, wheelArgs, true);
                // The content moved under a stationary cursor: re-evaluate hover so the row/control
                // now under the pointer highlights instead of the pre-scroll one (§M #7/#29/#39).
                // Only after a consumed scroll — a wheel over a non-scrolling area must not churn hover.
                _inputRouter?.RefreshHoverAtCursor();
                return;
            }
            current = current.Parent;
        }
        WheelRouted?.Invoke(target, wheelArgs, false);
    }

    /// <summary>A turn of the wheel at a point of the window, as the mouse sends it.</summary>
    internal void WheelAt(int x, int y, int delta, bool ctrl, bool shift)
    {
        var point = new POINT { X = ToPhysical(x), Y = ToPhysical(y) };
        NativeMethods.ClientToScreen(Handle, ref point);
        int flags = (ctrl ? NativeConstants.MK_CONTROL : 0) | (shift ? NativeConstants.MK_SHIFT : 0);
        HandleRetainedMouseWheel(
            NativeConstants.WM_MOUSEWHEEL,
            (IntPtr)((delta << 16) | flags),
            (IntPtr)((point.Y << 16) | (point.X & 0xFFFF))
        );
    }

    /// <summary>The client area in window units.</summary>
    internal Size ClientUnits
    {
        get
        {
            NativeMethods.GetClientRect(Handle, out var rect);
            return new Size(ToLogical(rect.Width), ToLogical(rect.Height));
        }
    }

    private void PropagateRetainedMode()
    {
        foreach (var child in Children)
        {
            child.IsVisualNode = true;
            child.OwnerWindow = this;
            if (child is ContainerControl cc)
                ContainerControl.PropagateVisualMode(cc);
        }
    }

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}

internal enum PaintKind
{
    None,
    Whole,
    Partial,
}
