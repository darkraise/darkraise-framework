namespace Darkraise.Win32UI.Controls;

using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Diagnostics;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public abstract partial class Control : IDisposable
{
    private ControlWindow? _nativeWindow;
    private bool _trackingMouse;

    // ── Geometry ──
    private int _x,
        _y,
        _width,
        _height;
    private bool _explicitWidth,
        _explicitHeight; // track if size was set by user vs by layout
    private int _authoredWidth,
        _authoredHeight; // the value from that user-set, untouched by ArrangeOverride writing back into _width/_height
    private bool _visible = true;
    private bool _enabled = true;

    /// <summary>
    /// Test hook for hosts in other assemblies: raised once per control at the end of <see cref="Control"/>'s own
    /// constructor, synchronously on the constructing thread, with the control being constructed. A derived
    /// constructor body has not run yet; derived field initializers, and any controls they create, have. A handler
    /// should read only the instance's identity and type. A handler's
    /// exception propagates out of the constructor.
    /// </summary>
    public static event Action<Control>? ConstructedForHostTest;

    /// <summary>
    /// Test hook for hosts in other assemblies: from this call on, creating a real window handle throws instead, as it
    /// does in this framework's own test suite. A host's test assembly calls it once, before any test builds a control,
    /// so a test that would create an HWND on a worker thread with no message pump fails at that call. One-way: nothing
    /// disarms the ban again.
    /// </summary>
    public static void DisallowHandleCreationForHostTest() => NativeWindow.DisallowHandleCreation = true;

    protected Control()
    {
        ConstructedForHostTest?.Invoke(this);
    }

    // ── Identity ──

    public IntPtr Handle => _nativeWindow?.Handle ?? IntPtr.Zero;
    public string Name { get; set; } = "";

    // ── Automation ──

    private static int s_lastAutomationKey;

    /// <summary>What UI Automation needs of a control, in one object made on first use: a window holds thousands of
    /// controls, most of them with none of it.</summary>
    private sealed class AutomationState
    {
        public int Key;
        public string? Name;
        public string? Id;
        public Automation.Providers.ControlElementProvider? Provider;
        public Popover? ExpandTarget;
    }

    private AutomationState? _automation;

    /// <summary>The name UI Automation reports; when null it falls back to the control's own text, then the label
    /// of the <see cref="Field"/> it sits in.</summary>
    public string? AutomationName
    {
        get => _automation?.Name;
        set
        {
            if (AutomationName == value)
                return;
            (_automation ??= new()).Name = value;
            Automation.Providers.AutomationEvents.NameChanged(this);
        }
    }

    /// <summary>The stable id UI Automation reports, for test tools to find this control by.</summary>
    public string? AutomationId
    {
        get => _automation?.Id;
        set
        {
            if (AutomationId != value)
                (_automation ??= new()).Id = value;
        }
    }

    /// <summary>This control's per-instance part of its UI Automation runtime id.</summary>
    internal int AutomationKey
    {
        get
        {
            var state = _automation ??= new();
            return state.Key != 0 ? state.Key : state.Key = Interlocked.Increment(ref s_lastAutomationKey);
        }
    }

    // Created only when a client navigates to the control, so a window no client reads holds no providers.
    internal Automation.Providers.ControlElementProvider AutomationProvider =>
        (_automation ??= new()).Provider ??= CreateAutomationProvider();

    /// <summary>The provider, or null when no client has reached this control.</summary>
    internal Automation.Providers.ControlElementProvider? ExistingAutomationProvider => _automation?.Provider;

    /// <summary>Creates the provider UI Automation reads this control through; a control with patterns overrides it.</summary>
    internal virtual Automation.Providers.ControlElementProvider CreateAutomationProvider() => new(this);

    /// <summary>The popup this control opens when UI Automation expands it (a <see cref="DropdownMenu"/> it triggers).</summary>
    internal Popover? AutomationExpandTarget
    {
        get => _automation?.ExpandTarget;
        set
        {
            if (!ReferenceEquals(AutomationExpandTarget, value))
                (_automation ??= new()).ExpandTarget = value;
        }
    }

    private Control? _parent;

    /// <summary>
    /// The owning control in the visual tree. Writing it bumps
    /// <see cref="HostSurfaceGeneration"/> here, at the single seam, so EVERY reparent invalidates
    /// the <see cref="HostSurface"/> caches — including writes outside <see cref="ContainerControl"/>
    /// (e.g. <c>ScrollViewer.ScrollbarOverlay</c>'s constructor). Chasing individual call sites
    /// would leave the invariant one new assignment away from silently breaking.
    /// </summary>
    public Control? Parent
    {
        get => _parent;
        internal set
        {
            if (ReferenceEquals(_parent, value))
                return;
            _parent = value;
            InvalidateHostSurfaces();
        }
    }

    // ── Dual-mode (HWND vs visual node) ──

    /// <summary>
    /// When true, this control operates as a visual node (no HWND).
    /// Set by ContainerControl when adding children in retained mode.
    /// </summary>
    internal bool IsVisualNode
    {
        get => field;
        set
        {
            if (field == value)
                return;
            field = value;
            (Parent as ContainerControl)?.InvalidatePaintSummary();
        }
    }

    private Window? _ownerWindow;

    /// <summary>
    /// The top-level Window that owns this visual tree.
    /// Used to bubble Invalidate() calls and access the render target.
    /// Set when the control is added to the visual tree.
    ///
    /// This is also the ATTACH seam for theme resync: every attach path in the framework
    /// (ContainerControl.Add/PropagateVisualMode, Window.PropagateRetainedMode, Swap/Toggle/
    /// Animate content swaps, DataGrid/TreeView cell hosts, …) sets this to a non-null value
    /// when re-parenting a control, including reattaching a previously-detached one (e.g. a
    /// NavigationHost cache hit or a TabControl tab reactivation). A control that was detached
    /// while a theme switch happened never received TokensChanged, so its cached BoxStyle is
    /// stale — <see cref="SyncThemeIfStale"/> catches that here instead of requiring every host
    /// to special-case cached, reattached subtrees.
    ///
    /// It is equally the DETACH seam: clearing it releases <see cref="TickScheduler"/>, so a control
    /// leaving a window stops driving that window's frame clock. Both directions must stay symmetric —
    /// Detach exists for re-parenting, so whatever is released here has to be restorable by the attach
    /// path above.
    /// </summary>
    internal Window? OwnerWindow
    {
        get => _ownerWindow;
        set
        {
            var previous = _ownerWindow;
            _ownerWindow = value;
            if (value is not null)
            {
                SyncThemeIfStale();
                RegisterTickIfRequested(value);
            }
            else if (previous is not null)
            {
                ReleaseTickRegistration();
                previous.InputRouter?.DisabledHoverMayBeLost();
            }
        }
    }

    /// <summary>
    /// The <see cref="FrameScheduler"/> this control registered with for continuous ticks, or null when
    /// it holds no registration. Held on the base — rather than in each registering control — so the
    /// detach path can release every control uniformly through <see cref="ReleaseTickRegistration"/>.
    /// Registering controls guard on this being null, which is what makes a re-attach re-register.
    /// </summary>
    internal FrameScheduler? TickScheduler;

    /// <summary>
    /// Drop this control's continuous-tick registration as it leaves a window's visual tree. Clearing
    /// the field is load-bearing, not tidying: every registering control treats a non-null
    /// <see cref="TickScheduler"/> as "already registered", so leaving it set would keep a re-attached
    /// control from ever registering again.
    /// </summary>
    private void ReleaseTickRegistration()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
    }

    /// <summary>Whether <see cref="StartFrameTicks"/> was called and <see cref="StopFrameTicks"/> hasn't
    /// cancelled it since. Lets a request made before this control has a window survive until attach.</summary>
    private bool _frameTicksRequested;

    /// <summary>
    /// Register with <paramref name="window"/>'s scheduler if a <see cref="StartFrameTicks"/> request is
    /// still pending and not already registered. Shared by <see cref="StartFrameTicks"/> itself (window
    /// already attached) and the <see cref="OwnerWindow"/> attach path (a request made before this control
    /// had an owner finally gets one to register against). Only controls that implement
    /// <see cref="IFrameTickable"/> actually register — the request flag alone does nothing.
    /// </summary>
    private void RegisterTickIfRequested(Window window)
    {
        if (!_frameTicksRequested || TickScheduler is not null || this is not IFrameTickable)
            return;
        TickScheduler = window.EnsureFrameScheduler();
        TickScheduler.RegisterContinuous(this);
    }

    /// <summary>
    /// Begin receiving continuous <see cref="IFrameTickable.OnFrameTick"/> calls (FX-06). Registers
    /// immediately if this control already has an <see cref="OwnerWindow"/>; otherwise the request is
    /// deferred until one is attached. <see cref="StopFrameTicks"/> or detaching from the visual tree
    /// both release the registration — no leak (the Spinner lesson).
    /// </summary>
    protected void StartFrameTicks()
    {
        _frameTicksRequested = true;
        if ((OwnerWindow ?? FindOwnerWindow()) is { } window)
            RegisterTickIfRequested(window);
    }

    /// <summary>Stop receiving continuous frame ticks requested via <see cref="StartFrameTicks"/>.</summary>
    protected void StopFrameTicks()
    {
        _frameTicksRequested = false;
        ReleaseTickRegistration();
    }

    /// <summary>The <see cref="ThemeManager.Generation"/> this control's cached state last synced to.</summary>
    private int _themeGeneration = ThemeManager.Generation;

    /// <summary>
    /// Resync against the current theme if this control missed <see cref="ThemeManager.TokensChanged"/>
    /// while detached. No-ops (a cheap int compare) once already in sync, so it costs nothing on the
    /// far more common "nothing changed" attach path.
    /// </summary>
    private void SyncThemeIfStale()
    {
        if (!IsThemeStale)
            return;
        // A binding may measure what is under this control, which attaches after it: bring that up to date first.
        if (TokenBindings.TryGetValue(this, out _))
            BatchHostLayouts(() => ContainerControl.RefreshThemeTree(this));
        else
            OnThemeChanged();
    }

    /// <summary>Whether this control missed a theme change while it was in no window.</summary>
    internal bool IsThemeStale => _themeGeneration != ThemeManager.Generation;

    /// <summary>
    /// Whether this control can receive keyboard focus.
    /// Default false; interactive controls (Button, TextBox, etc.) set true in their constructor.
    /// </summary>
    public bool Focusable { get; set; }

    /// <summary>
    /// Optional context menu for this control. When set, the keyboard invocation path (Shift+F10 or
    /// the Menu/Apps key while this control has focus) opens it anchored to this control's rect
    /// (overlays.md ContextMenu). Right-click handling stays a per-control concern; this is only the
    /// keyboard seam.
    /// </summary>
    public ContextMenu? ContextMenu { get; set; }

    /// <summary>Find the owning Window by walking up the parent chain.</summary>
    internal Window? FindOwnerWindow()
    {
        var current = Parent;
        while (current is not null)
        {
            if (current is Window w)
                return w;
            current = current.Parent;
        }
        return null;
    }

    // ── Geometry ──

    public int X
    {
        get => _x;
        set
        {
            _x = value;
            UpdateBounds();
        }
    }

    public int Y
    {
        get => _y;
        set
        {
            _y = value;
            UpdateBounds();
        }
    }

    /// <summary>
    /// The authored width. A change is laid out once before the window next paints: the host the change sits under
    /// is recorded and laid out by the next flush, so no manual layout call is needed. Re-asserting the current value
    /// does nothing.
    /// </summary>
    public int Width
    {
        get => _width;
        set
        {
            if (SetAuthoredWidth(value))
                PendingHostLayout.Request(this);
        }
    }

    /// <summary>The authored height, laid out like <see cref="Width"/>.</summary>
    public int Height
    {
        get => _height;
        set
        {
            if (SetAuthoredHeight(value))
                PendingHostLayout.Request(this);
        }
    }

    /// <summary>
    /// The authored-size operation behind <see cref="Width"/>: records the explicit flag and the authored value and
    /// updates the bounds, requesting no layout. Returns true when the authored value or the explicit flag changed.
    /// </summary>
    internal bool SetAuthoredWidth(int value)
    {
        bool changed = value != _authoredWidth || (value > 0) != _explicitWidth;
        // Authored bookkeeping runs even when value already equals _width — ArrangeOverride
        // writes _width directly, so a caller re-asserting that same number as an explicit size
        // must still record it here, above the early return.
        _explicitWidth = value > 0;
        _authoredWidth = value;
        if (_width == value)
            return changed;
        _width = value;
        UpdateBounds();
        return changed;
    }

    /// <summary>See <see cref="SetAuthoredWidth"/>, for <see cref="Height"/>.</summary>
    internal bool SetAuthoredHeight(int value)
    {
        bool changed = value != _authoredHeight || (value > 0) != _explicitHeight;
        // Identical value: UpdateBounds (invalidate / MoveWindow) is a no-op, so skip it. Without
        // this guard a continuous drag that re-sets the same height re-invalidates every move.
        // Authored bookkeeping still has to run first — see the matching comment on Width.
        _explicitHeight = value > 0;
        _authoredHeight = value;
        if (_height == value)
            return changed;
        _height = value;
        UpdateBounds();
        return changed;
    }

    /// <summary>True if Width was explicitly set by the user (not by layout arrangement).</summary>
    public bool HasExplicitWidth => _explicitWidth;

    /// <summary>True if Height was explicitly set by the user (not by layout arrangement).</summary>
    public bool HasExplicitHeight => _explicitHeight;

    /// <summary>
    /// The value last assigned to <see cref="Width"/> through its public setter. Unlike <see cref="Width"/>
    /// itself, <see cref="ArrangeOverride"/> never overwrites this, so a MeasureOverride that adds a fixed
    /// reserve on top of an explicit size can read the caller's original value instead of the previous
    /// pass's already-reserved arranged size. Meaningful only when <see cref="HasExplicitWidth"/> is true.
    /// </summary>
    protected int AuthoredWidth => _authoredWidth;

    /// <summary>See <see cref="AuthoredWidth"/>, for <see cref="Height"/>.</summary>
    protected int AuthoredHeight => _authoredHeight;

    /// <summary>
    /// Whether a stretching parent (currently <see cref="Layout.StackLayout"/> under
    /// <see cref="Layout.StackAlign.Stretch"/>) may size this control to the full cross-axis extent.
    /// Default true, so every control fills the cross axis exactly as before. A control returning false
    /// keeps its own measured cross-size and start-aligns instead — the opt-out seam behind
    /// <see cref="Button.FullWidth"/>. An explicit cross-axis size (Width in a column, Height in a row)
    /// already wins over stretch regardless of this flag.
    /// </summary>
    protected internal virtual bool StretchesCrossAxis => true;

    private int _minWidth,
        _maxWidth,
        _minHeight,
        _maxHeight;

    /// <summary>Lower bound applied to the measured width by <see cref="Measure"/>; 0 = unset (no minimum).</summary>
    public int MinWidth
    {
        get => _minWidth;
        set
        {
            if (_minWidth == value)
                return;
            _minWidth = value;
            RequestHostLayout();
        }
    }

    /// <summary>Upper bound applied to the measured width by <see cref="Measure"/>; 0 = unset (no maximum).</summary>
    public int MaxWidth
    {
        get => _maxWidth;
        set
        {
            if (_maxWidth == value)
                return;
            _maxWidth = value;
            RequestHostLayout();
        }
    }

    /// <summary>Lower bound applied to the measured height by <see cref="Measure"/>; 0 = unset (no minimum).</summary>
    public int MinHeight
    {
        get => _minHeight;
        set
        {
            if (_minHeight == value)
                return;
            _minHeight = value;
            RequestHostLayout();
        }
    }

    /// <summary>Upper bound applied to the measured height by <see cref="Measure"/>; 0 = unset (no maximum).</summary>
    public int MaxHeight
    {
        get => _maxHeight;
        set
        {
            if (_maxHeight == value)
                return;
            _maxHeight = value;
            RequestHostLayout();
        }
    }

    public Rectangle Bounds => new(X, Y, Width, Height);

    /// <summary>
    /// Maps a point in this control's local space to its window's client space, in logical pixels, through every
    /// parent's offset and child render transform (scrolling, zoom). For tools that drive a window from outside.
    /// </summary>
    public (float X, float Y) PointToWindow(float localX, float localY) => CoordinateMapper.ToWindow(this, localX, localY);

    public Margin Margin
    {
        get => _margin;
        set
        {
            if (_margin == value)
                return;
            _margin = value;
            RequestHostLayout();
        }
    }

    private Margin _margin;

    public Padding Padding
    {
        get => _padding;
        set
        {
            if (_padding == value)
                return;
            _padding = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    private Padding _padding;

    // ── Appearance ──

    /// <summary>Whether the control is shown. Setting it lays the host out at once, re-entering a layout pass in
    /// progress; framework code inside a layout pass calls <see cref="SetVisibleWithoutLayout"/> instead.</summary>
    public bool Visible
    {
        get => _visible;
        set
        {
            if (!SetVisibleWithoutLayout(value))
                return;
            // Layout managers skip invisible children, so a visibility flip changes the
            // arrangement — a repaint alone would leave a stale gap or overlap siblings.
            RequestHostLayout();
        }
    }

    /// <summary>Whether this control and every ancestor up to the root are <see cref="Visible"/>.</summary>
    internal bool IsVisibleInTree
    {
        get
        {
            for (var control = this; control is not null; control = control.Parent)
            {
                if (!control.Visible)
                    return false;
            }
            return true;
        }
    }

    /// <summary>Sets <see cref="Visible"/> without asking the host for a layout, for a container that
    /// flips several children as one structural change and then lays itself out once. Returns whether
    /// the value changed.</summary>
    internal bool SetVisibleWithoutLayout(bool value)
    {
        if (_visible == value)
            return false;
        _visible = value;
        (Parent as ContainerControl)?.InvalidatePaintSummary();
        OnVisibleChanged(value);
        if (!value)
        {
            OwnerWindow?.InputRouter?.FocusMayBeLost();
            OwnerWindow?.InputRouter?.DisabledHoverMayBeLost();
        }
        if (IsVisualNode)
            InvalidateHostWhole();
        else if (Handle != IntPtr.Zero)
            NativeMethods.ShowWindow(
                Handle,
                value
                    ? (Window.DrivenWithoutFocus ? NativeConstants.SW_SHOWNA : NativeConstants.SW_SHOW)
                    : NativeConstants.SW_HIDE
            );
        return true;
    }

    private protected virtual void OnVisibleChanged(bool isVisible) { }

    /// <summary>
    /// Has a screen reader say a text, for what changes without the focus moving there: a message that appears, or the row chosen
    /// in a list below a text box. It is said for this control, in the window it is in; without a screen reader nothing happens.
    /// </summary>
    /// <param name="text">What to say; an empty one is not said.</param>
    /// <param name="interrupts">Whether it takes the place of what was to be said before it, as for a choice that moves on.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    public void Announce(string text, bool interrupts = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > 0)
            Automation.Providers.AutomationEvents.Announce(this, text, interrupts);
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
                return;
            _enabled = value;
            // A control whose ComputeBoxStyle reads Enabled (e.g. a grouped Button's disabled
            // divider dropping to BorderSubtle) must rebuild its cached style here — the disabled
            // dim itself is a paint-time opacity multiply, so nothing else re-runs the compute.
            // Cheap universally: !UsesBoxModel returns immediately, and styles that don't depend
            // on Enabled hit the target-unchanged early return.
            InvalidateBoxStyle(animate: false);
            if (IsVisualNode)
                InvalidateVisualNode();
            else if (Handle != IntPtr.Zero)
                NativeMethods.EnableWindow(Handle, value);
            if (!value)
                OnDisabled();
            OnEnabledChanged();
            OwnerWindow?.InputRouter?.HoveredEnabledChanged(this);
            Automation.Providers.AutomationEvents.PropertyChanged(
                this,
                Automation.Providers.UiaProviderIds.IsEnabledProperty,
                value
            );
        }
    }

    /// <summary>
    /// Called when <see cref="Enabled"/> transitions to <c>false</c>. A control mid-interaction (a
    /// drag, a press) must end that interaction here rather than leave it dangling — going disabled
    /// gives the user no other way to finish it, and a mouse capture left held by a now-disabled
    /// control would keep swallowing every further mouse event in the window.
    /// </summary>
    protected virtual void OnDisabled() { }

    /// <summary>
    /// Called after every change of <see cref="Enabled"/>, both ways. The input router checks only the
    /// target's own <see cref="Enabled"/>, so a composite control mirrors the change onto the children
    /// that take input here.
    /// </summary>
    protected virtual void OnEnabledChanged() { }

    /// <summary>
    /// Opt-in flag: when true, the renderer dims this control's whole subtree through the shared opacity
    /// layer at <see cref="ThemeTokens.ReadOnlyOpacity"/> — a "read-only" look that reads as dimmed-but-still-
    /// interactive, distinctly lighter than the <see cref="Enabled"/>-false dim. <see cref="Enabled"/> stays
    /// true, so focus and hit-testing are unaffected, and a disabled control's dim wins over this one (they
    /// never stack). Defaults to false, so every existing control is unchanged; each control opts in for itself.
    /// </summary>
    protected internal virtual bool IsReadOnlyVisual => false;

    /// <summary>
    /// Whether this control, disabled, paints colours of its own for that state, so the renderer leaves out the
    /// <see cref="ThemeTokens.DisabledOpacity"/> dim. A dimmed disabled ancestor still dims it with the rest of
    /// its subtree.
    /// </summary>
    internal virtual bool PaintsOwnDisabledLook => false;

    /// <summary>
    /// Alpha multiplier applied when this control (and its descendants) are painted.
    /// Range: 0.0 (fully transparent) to 1.0 (fully opaque, default).
    /// Values are clamped. Setting this property calls <see cref="Invalidate()"/>.
    /// </summary>
    public float Opacity
    {
        get => _opacity;
        set
        {
            var clamped = Math.Clamp(value, 0f, 1f);
            if (MathF.Abs(_opacity - clamped) < 0.001f)
                return;
            _opacity = clamped;
            Invalidate();
        }
    }
    private float _opacity = 1f;

    /// <summary>
    /// Returns the background color this control paints.
    /// Override in containers that paint a specific background.
    /// Children use Parent.GetPaintedBackground() for back-buffer pre-fill.
    /// </summary>
    public virtual Color GetPaintedBackground() => ThemeManager.Current.Background;

    /// <summary>
    /// Resolves the background color that appears behind this control (from parent).
    /// Used to pre-fill the back buffer so labels are "transparent" and rounded
    /// controls don't show black corners.
    /// </summary>
    // With no parent the walk ends at the theme's background: asking this control's own GetPaintedBackground would
    // never end for a container that defers to its parent.
    internal Color GetInheritedBackground() => Parent?.GetPaintedBackground() ?? ThemeManager.Current.Background;

    // ── Host-surface resolution (design-system.md §3.1) ──

    /// <summary>
    /// Bumped whenever the surface topology changes anywhere (reparenting, a Panel's Surface /
    /// BackgroundColor, a HostSurfaceOverride) — the <see cref="HostSurface"/> caches stamp
    /// against it, mirroring the <see cref="ThemeManager.Generation"/> staleness pattern.
    /// </summary>
    private static int _hostSurfaceGeneration;

    internal static int HostSurfaceGeneration => Volatile.Read(ref _hostSurfaceGeneration);

    internal static void InvalidateHostSurfaces() => Interlocked.Increment(ref _hostSurfaceGeneration);

    private SurfaceLevel _hostSurfaceCache;
    private int _hostSurfaceStamp = -1;

    /// <summary>
    /// The <see cref="SurfaceLevel"/> a descendant of this control rests on — i.e. the surface
    /// this control paints. Only genuine surface painters override; as of Task 8.3 Wave 0 the full
    /// set is <see cref="Panel"/> (its <see cref="Panel.Surface"/>), <see cref="Window"/> (Base),
    /// <see cref="Popover"/> and its <see cref="Tooltip"/> subclass (Overlay),
    /// <see cref="MenuPopup"/> (Overlay), and <see cref="ModalDialog"/> / <see cref="Drawer"/>
    /// (Raised). Deliberately NOT keyed on <see cref="GetPaintedBackground"/>, which is a
    /// back-buffer pre-fill fallback that reports SurfaceBase for every container.
    /// </summary>
    protected internal virtual SurfaceLevel? ProvidedSurface => null;

    private SurfaceLevel? _hostSurfaceOverride;

    /// <summary>
    /// Explicit declaration of the surface this control (and its subtree) rests on, winning over
    /// the <see cref="HostSurface"/> parent walk. Needed only where the walk cannot see the real
    /// host: subtrees attached outside the tree (hosts that set <see cref="OwnerWindow"/> but not
    /// <see cref="Parent"/> — DataGrid cell/header hosts, TreeView hosts, the code editor's find
    /// bar) and panels whose <c>BackgroundColor</c> is a custom color outside the token ladder.
    /// </summary>
    public SurfaceLevel? HostSurfaceOverride
    {
        get => _hostSurfaceOverride;
        set
        {
            if (_hostSurfaceOverride == value)
                return;
            _hostSurfaceOverride = value;
            InvalidateHostSurfaces();
        }
    }

    /// <summary>
    /// The surface this control rests on, resolved from the nearest ancestor that paints one
    /// (<see cref="ProvidedSurface"/>) or declares one (<see cref="HostSurfaceOverride"/>);
    /// <see cref="SurfaceLevel.Base"/> when the walk dead-ends. State fills derive their hover /
    /// press steps from this via <see cref="SurfaceStepping"/> so the same control is correct on
    /// every host (§3.1's overlay-hover rule). Cached per topology generation — the level is
    /// structural, so theme switches need no invalidation (colors are read live from Tokens).
    /// </summary>
    public SurfaceLevel HostSurface
    {
        get
        {
            if (_hostSurfaceStamp != HostSurfaceGeneration)
            {
                _hostSurfaceCache = ResolveHostSurface();
                _hostSurfaceStamp = HostSurfaceGeneration;
            }
            return _hostSurfaceCache;
        }
    }

    private SurfaceLevel ResolveHostSurface()
    {
        // Own override first — an explicit consumer statement about what this subtree rests on.
        if (_hostSurfaceOverride is { } self)
            return self;

        for (var c = Parent; c is not null; c = c.Parent)
        {
            // What an ancestor paints is directly behind us; what it declares it rests on only
            // shows through when it paints nothing itself.
            if (c.ProvidedSurface is { } provided)
                return provided;
            if (c._hostSurfaceOverride is { } declared)
                return declared;
        }

        return SurfaceLevel.Base;
    }

    // ── Interaction State ──

    private bool _isHovered;
    private bool _isPressed;

    // Invalidate() repaints controls that paint their hover/pressed appearance directly from these flags
    // (e.g. an indicator fill) rather than folding the state into the box style — InvalidateBoxStyle alone
    // short-circuits when the computed box style is unchanged, so such a control would not repaint until
    // some unrelated control forced a full-window paint. InvalidateBoxStyle classifies the §7 tempo here,
    // at the base seam, so every box-model control gets the right hover/press duration by inheritance —
    // a derived OnMouseEnter/Leave/Down/Up override that calls InvalidateBoxStyle() afterwards just hits
    // the "already at target" early-return.
    public bool IsHovered
    {
        get => _isHovered;
        protected internal set
        {
            if (_isHovered == value)
                return;
            _isHovered = value;
            Invalidate();
            InvalidateBoxStyle(kind: value ? StateChangeKind.HoverIn : StateChangeKind.HoverOut);
        }
    }

    private bool _isPointerWithin;

    /// <summary>
    /// Whether the pointer is over this control or any control inside it. <see cref="IsHovered"/> tracks
    /// only the deepest control under the pointer, so a container is left whenever the pointer moves onto
    /// one of its own children; chrome that belongs to a whole subtree, such as a toolbar shown while the
    /// pointer is anywhere in a panel, follows this instead.
    /// </summary>
    public bool IsPointerWithin
    {
        get => _isPointerWithin;
        internal set
        {
            if (_isPointerWithin == value)
                return;
            _isPointerWithin = value;
            PointerWithinChanged?.Invoke();
        }
    }

    /// <summary>Raised when <see cref="IsPointerWithin"/> changes.</summary>
    public event Action? PointerWithinChanged;

    public bool IsPressed
    {
        get => _isPressed;
        protected internal set
        {
            if (_isPressed == value)
                return;
            _isPressed = value;
            Invalidate();
            InvalidateBoxStyle(kind: value ? StateChangeKind.PressIn : StateChangeKind.PressOut);
        }
    }

    // Focus rings are usually baked into the computed box style, so the cached style must be
    // rebuilt (not just repainted) when focus changes; the extra Invalidate covers controls
    // that paint from the flag directly. animate:false — focus feedback must snap, not fade.
    public bool IsFocused
    {
        get => _isFocused;
        protected internal set
        {
            if (_isFocused == value)
                return;
            _isFocused = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
        }
    }

    private bool _isFocused;

    /// <summary>
    /// When false, this control is transparent to hit-testing — mouse events
    /// fall through to whatever's underneath. Defaults to true. Used by
    /// decorative children (e.g. icon + label inside a clickable row) that
    /// should not interrupt the parent's hover/click flow.
    /// </summary>
    public bool IsHitTestVisible { get; set; } = true;

    private bool _paintOnTop;

    /// <summary>When true, this child is painted AFTER its non-<see cref="PaintOnTop"/> siblings (a higher
    /// z-layer within the same parent) while keeping its position in the child list for layout and
    /// hit-testing. Lets a docked overlay (e.g. a persistent edge rail) stay on top of a <c>Fill</c> sibling
    /// that must be arranged last. This raises the whole SUBTREE, so two <see cref="PaintOnTop"/> siblings
    /// share one layer and resolve by child-list position; ink that must outrank a neighbour's body rather
    /// than a neighbour's subtree belongs in <see cref="PaintsOverlayDecoration"/> instead.</summary>
    public bool PaintOnTop
    {
        get => _paintOnTop;
        set
        {
            if (_paintOnTop == value)
                return;
            _paintOnTop = value;
            (Parent as ContainerControl)?.InvalidatePaintSummary();
            Invalidate();
        }
    }

    /// <summary>
    /// When true, this control's <see cref="OnPaintForeground"/> draws an overlay DECORATION — ink that
    /// deliberately straddles the control's own box, such as a <c>Badge</c>'s count pill hanging off the
    /// corner of the control it wraps. The renderer hoists such a paint out of this control's own bracket
    /// into an overlay layer that runs after every body in its scope. Two different things bound that
    /// scope, and they bound it differently: the layer runs AT the nearest ancestor that clips, transforms
    /// or fades its children, and it stops INSIDE any ancestor whose subtree holds a visible
    /// <see cref="IsTopmostOverlay"/> control, which the decoration must never cross — such an ancestor
    /// hoists nothing, so each of its children hosts a layer of its own one level down.
    /// <see cref="PaintOnTop"/> alone cannot
    /// achieve this: it raises whole SUBTREES, so two adjacent badges share one layer and the later
    /// badge's opaque body still lands on the earlier badge's pill. The layer is emitted inside the
    /// hosting scope's child clip, so a clipping ancestor still trims the decoration exactly as before.
    /// Defaults to false — every other <see cref="OnPaintForeground"/> (scrollbar thumbs and the like)
    /// keeps painting in place, above its own children only.
    /// </summary>
    internal virtual bool PaintsOverlayDecoration => false;

    /// <summary>
    /// False for a control that must paint even where a clipping ancestor hides it (it virtualises or
    /// caches against its own paint); it is still skipped outside the dirty rectangle.
    /// </summary>
    internal virtual bool AllowsPaintCulling => true;

    /// <summary>
    /// When true, this control is a window-level overlay — a <c>ModalDialog</c>, <c>Drawer</c>,
    /// <c>Sheet</c> or <c>Toast</c> — that attaches to its parent as a TOPMOST child and must stay above
    /// everything its siblings paint. Nothing may be composited over it from a sibling subtree, so while
    /// this control is VISIBLE, any scope whose SUBTREE contains it — at any depth, not merely its
    /// immediate parent — refuses to hoist its children's <see cref="PaintsOverlayDecoration"/> ink past
    /// itself: each of that scope's children hosts its own overlay layer and a decoration stays inside the
    /// subtree it belongs to. Both qualifiers are load-bearing. Depth: one plain wrapper panel around a
    /// dialog defeats a direct-child-only test, and the ancestor hoists straight over the scrim again.
    /// Visibility: a closed overlay sets <c>Visible</c> false and paints nothing, so it imposes no barrier
    /// — parking one in the tree and toggling <c>IsOpen</c> is the idiomatic pattern, and treating a
    /// parked one as live would disable the overlay layer for every badge in the window. Without this
    /// marker a badge in a header would float over the dialog's scrim and card, because layout primitives
    /// do not clip and the layer would otherwise run at the window root.
    /// </summary>
    internal virtual bool IsTopmostOverlay => false;

    /// <summary>
    /// When true this control AND its entire subtree are skipped by hit-testing —
    /// unlike <see cref="IsHitTestVisible"/>, which still lets children capture.
    /// Closing overlays (Dialog, Drawer) set this so their leave animation does not
    /// swallow clicks meant for the UI underneath.
    /// </summary>
    internal bool IsHitTestTransparent { get; set; }

    /// <summary>
    /// When true, this control captures clicks instead of letting them drag
    /// the window when it lives inside a <see cref="WindowTitleBar"/>'s
    /// <c>Content</c> slot. Defaults to false — decorative children let the
    /// drag pass through. Interactive controls are auto-detected via
    /// <see cref="Focusable"/> and a non-default <see cref="Cursor"/>, so most
    /// consumers never need to set this explicitly.
    /// </summary>
    public bool IsTitleBarInteractive { get; set; }

    /// <summary>
    /// True when focus was gained via keyboard (Tab) — mirrors CSS :focus-visible.
    /// Controls should use this instead of IsFocused for focus ring rendering.
    /// </summary>
    public bool IsFocusVisible
    {
        get => _isFocusVisible;
        protected internal set
        {
            if (_isFocusVisible == value)
                return;
            _isFocusVisible = value;
            InvalidateBoxStyle(animate: false);
            Invalidate();
            FocusVisibleChanged?.Invoke();
        }
    }

    /// <summary>
    /// Raised whenever <see cref="IsFocusVisible"/> flips — including the router's same-control
    /// reconcile, which changes ring state WITHOUT re-firing focus events. Wrapper shells
    /// (AdornedInput, NumberInput, ...) key their §6 halo off an inner field's ring state and must
    /// restyle on exactly this transition; focus events alone would leave them a stale halo.
    /// </summary>
    internal event Action? FocusVisibleChanged;

    private bool _isFocusVisible;

    /// <summary>
    /// Cursor to show when the mouse is over this control.
    /// Use CursorType.Arrow (default) or CursorType.Hand for clickable controls.
    /// </summary>
    public CursorType Cursor { get; set; } = CursorType.Arrow;

    /// <summary>The cursor a host shows over this control: <see cref="Cursor"/>, but the arrow while it paints its own
    /// disabled look, since a hand would promise a click.</summary>
    internal CursorType HoverCursor => PaintsOwnDisabledLook ? CursorType.Arrow : Cursor;

    /// <summary>Custom cursor for this control; wins over <see cref="Cursor"/> when non-null. FX-08.</summary>
    public CustomCursor? CustomCursor { get; set; }

    /// <summary>
    /// Shows this control's <see cref="Cursor"/> or <see cref="CustomCursor"/> now rather than at the next mouse
    /// message. Windows applies a cursor only on WM_SETCURSOR, which a key press never sends, so a cursor that
    /// changes with a modifier key would otherwise wait for the pointer to move. A no-op unless this control
    /// holds the mouse capture, or is hovered with the pointer inside its window's client area.
    /// </summary>
    public void ApplyCursorNow() => (OwnerWindow ?? FindOwnerWindow())?.RefreshCursor(this);

    public event Action? Click;

    /// <summary>Fired when the cursor enters the control's hit area. Pairs with <see cref="MouseExited"/>.</summary>
    public event Action? MouseEntered;

    /// <summary>Fired when the cursor leaves the control's hit area.</summary>
    public event Action? MouseExited;

    // Beside the controls rather than in fields of each: only a target of a tooltip with ShowWhenDisabled has an entry.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, DisabledHover> DisabledHovers = [];

    private sealed class DisabledHover
    {
        public Action? Entered;
        public Action? Exited;
    }

    /// <summary>Raised when the pointer comes onto this control while it is disabled. A disabled control gets no
    /// <see cref="MouseEntered"/>; this is for a <see cref="Tooltip"/> that says why it is disabled.</summary>
    internal event Action DisabledMouseEntered
    {
        add => DisabledHovers.GetOrCreateValue(this).Entered += value;
        remove => DisabledHovers.GetOrCreateValue(this).Entered -= value;
    }

    /// <summary>Counterpart of <see cref="DisabledMouseEntered"/>: the pointer left, or the control was enabled, hidden
    /// or taken out of the tree under it. May be raised again after it was already left.</summary>
    internal event Action DisabledMouseExited
    {
        add => DisabledHovers.GetOrCreateValue(this).Exited += value;
        remove => DisabledHovers.GetOrCreateValue(this).Exited -= value;
    }

    /// <summary>Whether a tooltip with <see cref="Tooltip.ShowWhenDisabled"/> listens to this control.</summary>
    internal bool HearsDisabledHover => DisabledHovers.TryGetValue(this, out var hover) && hover.Entered is not null;

    internal void RaiseDisabledMouseEntered()
    {
        if (DisabledHovers.TryGetValue(this, out var hover))
            hover.Entered?.Invoke();
    }

    internal void RaiseDisabledMouseExited()
    {
        if (DisabledHovers.TryGetValue(this, out var hover))
            hover.Exited?.Invoke();
    }

    // ── Box Model ──

    /// <summary>
    /// When true, the renderer handles bg/border/shadow/focus-ring/clip via BoxStyle.
    /// When false (default), the legacy OnPaint path is used. A control sets it in its constructor, before
    /// <see cref="ComputeBoxStyle"/> is first read; until it does, that override is never painted.
    /// </summary>
    protected internal bool UsesBoxModel { get; set; }

    // Shared slots are read-only. Once a control has a custom style it owns its slot
    // for subsequent updates, including transitions back through the default style.
    private static readonly StrongBox<BoxStyle> DefaultStyle = new(BoxStyle.Default);
    private static readonly StrongBox<BoxStyle> UnclippedStyle = new(new BoxStyle { ClipChildren = false });
    private StrongBox<BoxStyle> _currentBoxStyle = DefaultStyle;

    // The first layout can visit tens of thousands of plain visual nodes.
    // Avoid copying and comparing two full styles (including shadow spans) there.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void StoreBoxStyle(in BoxStyle style)
    {
        if (_currentBoxStyle != DefaultStyle && _currentBoxStyle != UnclippedStyle)
            _currentBoxStyle.Value = style;
        else if (
            style.Background is null
            && style.BackgroundGradient is null
            && style.BorderColor is null
            && style.BorderWidth == 0
            && style.BorderThickness is null
            && style.Radius == default
            && style.FocusRing is null
            && !style.ClipContent
            && style.Opacity == 1
            && style.Shadows.IsEmpty
        )
            _currentBoxStyle = style.ClipChildren ? DefaultStyle : UnclippedStyle;
        else
            _currentBoxStyle = new(style);
    }

    private bool _boxStyleInitialized;

    private sealed class BorderOverrides
    {
        internal Color? Color;
        internal BorderThickness? Thickness;
        internal int? Radius;
    }

    private BorderOverrides? _borderOverrides;

    /// <summary>Per-control transition engine, created on first animated style change.</summary>
    internal TransitionEngine? BoxTransition { get; private set; }

    /// <summary>The style this control rests at: the last one built, which a running transition is heading for.</summary>
    private BoxStyle RestingBoxStyle
    {
        get
        {
            if (!_boxStyleInitialized && UsesBoxModel)
            {
                StoreBoxStyle(BuildBoxStyle());
                _boxStyleInitialized = true;
            }
            return _currentBoxStyle.Value;
        }
    }

    /// <summary>The cached box style used by the renderer. Returns the transition's current value when animating.</summary>
    internal BoxStyle CurrentBoxStyle => BoxTransition is { IsAnimating: true } ? BoxTransition.Current : RestingBoxStyle;

    /// <summary>
    /// Declare visual properties based on current state.
    /// Override in controls that use the box model rendering path.
    /// </summary>
    protected virtual BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    // ── Universal border knobs (WPF Border parity) ──
    // These override whatever a control's own ComputeBoxStyle produces for its border, applied centrally
    // in ApplyBorderOverrides so EVERY box-model control supports them without per-control code.

    /// <summary>
    /// Border colour override (WPF <c>Border.BorderBrush</c>). When set, replaces the colour this control
    /// computes for its border, giving it a 1px width if it had none. Null = keep the control's own border.
    /// </summary>
    public Color? BorderColor
    {
        get => _borderOverrides?.Color;
        set
        {
            if (_borderOverrides?.Color == value)
                return;
            (_borderOverrides ??= new()).Color = value;
            InvalidateBoxStyle(); // animate colour changes (matches box-model colour transitions)
            RequestHostLayout(); // a colour on a borderless control turns on a 1px edge
        }
    }

    /// <summary>
    /// Per-edge border thickness override (WPF <c>Border.BorderThickness</c>). When set, overrides the
    /// control's thickness (defaulting the colour to the theme border if it had none). A uniform value
    /// honours <see cref="CornerRadius"/>; non-uniform edges render square corners.
    /// </summary>
    public BorderThickness? BorderThickness
    {
        get => _borderOverrides?.Thickness;
        set
        {
            if (_borderOverrides?.Thickness == value)
                return;
            (_borderOverrides ??= new()).Thickness = value;
            InvalidateBoxStyle(animate: false);
            RequestHostLayout(); // thickness changes the content inset
        }
    }

    /// <summary>
    /// Uniform corner radius override (WPF <c>Border.CornerRadius</c>). When set, overrides the control's
    /// corner radius. Null = keep the control's own radius (which typically tracks the theme Radius axis).
    /// </summary>
    public int? CornerRadius
    {
        get => _borderOverrides?.Radius;
        set
        {
            if (_borderOverrides?.Radius == value)
                return;
            (_borderOverrides ??= new()).Radius = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>
    /// Build the final box style: the control's own <see cref="ComputeBoxStyle"/>, then the universal border
    /// overrides (unless <see cref="AllowsChromeOverrides"/> is false), then the universal overflow/clip
    /// override. The focus ring's effective width and radius are derived centrally on <see cref="BoxStyle"/>
    /// (<see cref="BoxStyle.EffectiveFocusRingWidth"/> / <see cref="BoxStyle.EffectiveRadius"/>) and read by
    /// the single ring painter, so there is nothing per-control to reconcile here. Every paint path reads the
    /// result via <see cref="CurrentBoxStyle"/>.
    /// </summary>
    private BoxStyle BuildBoxStyle()
    {
        var s = ComputeBoxStyle();
        if (_borderOverrides is { } overrides && AllowsChromeOverrides)
            s = ApplyBorderOverrides(s, overrides);
        return ApplyOverflowOverride(s);
    }

    /// <summary>
    /// Whether this control accepts the universal <see cref="BorderColor"/> / <see cref="BorderThickness"/> /
    /// <see cref="CornerRadius"/> overrides (see <see cref="ApplyBorderOverrides"/>). Defaults to
    /// <see langword="true"/> so every existing control keeps applying them exactly as before. A control
    /// overrides this to <see langword="false"/> to lock its chrome to a fixed shape regardless of what a
    /// consumer sets on those properties — the properties themselves stay settable, but
    /// <see cref="BuildBoxStyle"/> quietly skips layering them onto the computed style. This does not affect
    /// <see cref="ApplyOverflowOverride"/>, which always runs.
    /// </summary>
    protected virtual bool AllowsChromeOverrides => true;

    /// <summary>
    /// Applies an explicit consumer <c>Overflow</c> override (see <see cref="ContainerControl.Overflow"/>) on
    /// top of whatever the control's own <see cref="ComputeBoxStyle"/> computed for
    /// <see cref="BoxStyle.ClipChildren"/> — a no-op on a plain <see cref="Control"/>, which has no children to
    /// clip; <see cref="ContainerControl"/> overrides it so the override wins regardless of how a subclass set
    /// <see cref="BoxStyle.ClipChildren"/> inside its own <see cref="ComputeBoxStyle"/>.
    /// </summary>
    protected virtual BoxStyle ApplyOverflowOverride(BoxStyle s) => s;

    /// <summary>Apply the universal border overrides on top of a control's own computed style.</summary>
    private static BoxStyle ApplyBorderOverrides(BoxStyle s, BorderOverrides overrides)
    {
        if (overrides.Color is { } c)
            s = s with { BorderColor = c, BorderWidth = s.BorderWidth > 0f ? s.BorderWidth : 1f };
        if (overrides.Thickness is { } t)
        {
            s = s with { BorderThickness = t, BorderColor = s.BorderColor ?? Tokens.Border };
            // Single-stroke paint paths (TextBox.OnPaint, FillRoundedRectWithBorder) read the scalar
            // BorderWidth, so a uniform override must thread into it too. The renderer's per-edge path
            // reads EffectiveBorderThickness, so non-uniform edges are unaffected.
            if (t.IsUniform)
                s = s with { BorderWidth = t.Uniform };
        }
        if (overrides.Radius is { } r)
            s = s with { Radius = new CornerRadius(r) };
        return s;
    }

    /// <summary>
    /// <paramref name="content"/> plus this control's <see cref="Padding"/> and the border the renderer insets
    /// <see cref="OnPaintContent"/> by, for a control that sizes itself from its content. The border comes from the
    /// resting style, consumer overrides included, rounded up per edge as <c>VisualTreeRenderer.ComputeContentArea</c>
    /// rounds it, so the measured box always holds the content box the renderer paints into and a running transition
    /// never changes the measure. <c>InflateByBoxInsets(Size.Empty)</c> is the insets alone.
    /// </summary>
    protected Size InflateByBoxInsets(Size content)
    {
        var (left, top, right, bottom) = RestingBorderInsets();
        int horizontal = left + right + Padding.Horizontal;
        int vertical = top + bottom + Padding.Vertical;
        return new Size(MarginMath.Add(content.Width, horizontal), MarginMath.Add(content.Height, vertical));
    }

    /// <summary>
    /// The content box <see cref="OnPaintContent"/> receives, in this control's local coordinates: inside the resting
    /// border (as <see cref="InflateByBoxInsets"/> reads it) and <see cref="Padding"/>. Hit-testing, pointer mapping and
    /// child positions read it, so a press lands on what is painted.
    /// </summary>
    internal Layout.Rectangle LocalContentBox()
    {
        var (left, top, right, bottom) = RestingBorderInsets();
        return new Layout.Rectangle(
            left + Padding.Left,
            top + Padding.Top,
            Math.Max(0, Width - left - right - Padding.Horizontal),
            Math.Max(0, Height - top - bottom - Padding.Vertical)
        );
    }

    /// <summary>
    /// The border the renderer insets this control's content box by, per edge: the resting style's effective
    /// thickness, consumer overrides included, rounded up as <c>VisualTreeRenderer.ComputeContentArea</c> rounds it.
    /// </summary>
    private protected (int Left, int Top, int Right, int Bottom) RestingBorderInsets()
    {
        var border = RestingBoxStyle.EffectiveBorderThickness;
        return (
            (int)MathF.Ceiling(border.Left),
            (int)MathF.Ceiling(border.Top),
            (int)MathF.Ceiling(border.Right),
            (int)MathF.Ceiling(border.Bottom)
        );
    }

    /// <summary>
    /// Paint only the unique interior content (text, checkmark, thumb, etc.).
    /// Called by the renderer after it has painted background, border, shadow, and clipping.
    /// contentArea is the CSS content-box (inside border and padding).
    /// </summary>
    protected internal virtual void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea) { }

    /// <summary>
    /// Paint over-children overlay (scrollbar thumbs, focus rings on top of
    /// scrollable content, drag previews, etc.). Called by the renderer
    /// AFTER children have been rendered and any ClipChildren clip has been
    /// removed, so the overlay sits on top of the whole control's footprint.
    /// </summary>
    protected internal virtual void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea) { }

    /// <summary>
    /// Recompute and cache the BoxStyle. When attached to a Window with a FrameScheduler, starts an
    /// animated transition from the current visual state to the new computed style, timed per the
    /// design-system §7 tempo for <paramref name="kind"/> (resolved from live theme tokens, never a
    /// cached value). Otherwise, applies instantly.
    /// </summary>
    protected void InvalidateBoxStyle(bool animate = true, StateChangeKind kind = StateChangeKind.Toggle)
    {
        if (!UsesBoxModel)
            return;

        // A style never built has nothing on screen to animate from, and its lazy build would already see the new
        // state and match the target, skipping the repaint: the first change swaps and invalidates instead.
        var built = _boxStyleInitialized;
        var previous = built ? CurrentBoxStyle : default;
        var target = BuildBoxStyle();
        _boxStyleInitialized = true;
        if (built && _currentBoxStyle.Value == target)
            return;

        var window = OwnerWindow ?? FindOwnerWindow();
        var scheduler = animate && built ? window?.FrameScheduler : null;

        StoreBoxStyle(target);
        if (scheduler is not null)
        {
            // Animated path: transition from current visual state to target
            BoxTransition ??= new TransitionEngine();
            BoxTransition.Start(previous, target, ResolveTransitionDurationMs(kind));
            scheduler.Register(this);
        }
        else
        {
            // Instant swap (no scheduler, no window, or theme change)
            BoxTransition = null;
        }

        if (IsVisualNode)
            InvalidateVisualNode();
        else
            Invalidate();
    }

    /// <summary>
    /// The single §7 kind→duration resolution point. Reads <see cref="Tokens"/> live at call time — a
    /// later reduced-motion phase clamps its result to 0 here, at this one funnel, instead of at every
    /// call site.
    /// </summary>
    [ThemeExempt(
        "PressIn => 0 is the spec-mandated instant press-in — design-system.md §6 states table: Pressed "
            + "'applied instantly (0ms in, 90ms out)'; 0 = no animation, not a duration choice"
    )]
    private static float ResolveTransitionDurationMs(StateChangeKind kind) =>
        kind switch
        {
            StateChangeKind.HoverIn => ThemeTokens.MotionMicroMs,
            StateChangeKind.HoverOut => ThemeTokens.HoverOutMs,
            StateChangeKind.PressIn => 0f,
            StateChangeKind.PressOut => ThemeTokens.MotionMicroMs,
            StateChangeKind.Toggle => ThemeTokens.MotionStateMs,
            _ => ThemeTokens.MotionStateMs,
        };

    // ── HWND Lifecycle ──

    protected virtual string GetWindowClassName() => "DarkraiseControl";

    protected virtual string? GetWindowText() => null;

    protected virtual uint GetWindowStyle() => NativeConstants.WS_CHILD | NativeConstants.WS_VISIBLE;

    protected virtual uint GetWindowExStyle() => 0;

    protected virtual uint GetExtraClassStyle() => 0;

    public void CreateHandle(IntPtr parentHandle)
    {
        // Layout runs in logical units but CreateWindowExW takes physical pixels. This control has
        // no handle to read a DPI from yet, so the owner window's applied scale — or the parent
        // window's, for a control not attached to one — is what applies.
        var (x, y, w, h) = DpiUtil.ToPhysicalBounds(
            _x,
            _y,
            _width,
            _height,
            OwnerWindow?.DpiScale ?? DpiUtil.ScaleFor(parentHandle)
        );
        CreateHandleCore(parentHandle, x, y, w, h);
    }

    protected void CreateHandleCore(IntPtr parentHandle, int x, int y, int width, int height)
    {
        _nativeWindow ??= new ControlWindow(this);
        if (_nativeWindow.IsCreated)
            return;

        _nativeWindow.CreateHandle(
            GetWindowClassName(),
            GetWindowText(),
            GetWindowStyle(),
            GetWindowExStyle(),
            x,
            y,
            width,
            height,
            parentHandle,
            GetExtraClassStyle()
        );

        ThemeManager.TokensChanged += OnThemeChanged;
        SyncThemeIfStale();
        OnHandleCreated();
    }

    public void DestroyHandle()
    {
        if (_nativeWindow is not { IsCreated: true })
            return;

        ThemeManager.TokensChanged -= OnThemeChanged;
        OnHandleDestroyed();
        _nativeWindow.DestroyHandle();
    }

    /// <summary>Takes the subscription <see cref="CreateHandleCore"/> takes, without a handle.</summary>
    internal void SubscribeHandleThemeForTest() => ThemeManager.TokensChanged += OnThemeChanged;

    protected virtual void OnHandleCreated() { }

    protected virtual void OnHandleDestroyed() { }

    // ── WndProc dispatch ──

    internal virtual IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            return msg switch
            {
                NativeConstants.WM_SIZE => HandleResize(lParam),
                NativeConstants.WM_MOUSEMOVE => HandleMouseMove(lParam),
                NativeConstants.WM_MOUSELEAVE => HandleMouseLeave(),
                NativeConstants.WM_LBUTTONDOWN => HandleMouseDown(MouseButton.Left, lParam),
                NativeConstants.WM_LBUTTONUP => HandleMouseUp(MouseButton.Left, lParam),
                NativeConstants.WM_RBUTTONDOWN => HandleMouseDown(MouseButton.Right, lParam),
                NativeConstants.WM_RBUTTONUP => HandleMouseUp(MouseButton.Right, lParam),
                NativeConstants.WM_SETFOCUS => HandleGotFocus(),
                NativeConstants.WM_KILLFOCUS => HandleLostFocus(),
                NativeConstants.WM_KEYDOWN => HandleKeyDown(wParam, lParam),
                NativeConstants.WM_KEYUP => HandleKeyUp(wParam, lParam),
                NativeConstants.WM_CHAR => HandleCharMsg(wParam),
                NativeConstants.WM_DPICHANGED => HandleDpiChanged(wParam, lParam),
                NativeConstants.WM_SETCURSOR => HandleSetCursor(lParam),
                NativeConstants.WM_MOUSEWHEEL => HandleWheelMessage(msg, wParam, lParam),
                NativeConstants.WM_MOUSEHWHEEL => HandleWheelMessage(msg, wParam, lParam),
                _ => NativeMethods.DefWindowProcW(Handle, msg, wParam, lParam),
            };
        }
        catch (EntryPointNotFoundException)
        {
            // EntryPointNotFoundException is a hard config error — let it propagate on debug builds
            // so it's caught during development, but fall back on release for robustness.
#if DEBUG
            throw;
#else
            return NativeMethods.DefWindowProcW(Handle, msg, wParam, lParam);
#endif
        }
    }

    // ── Message handlers ──

    // WM_SIZE and mouse messages carry physical pixels; the control itself lives in logical units.
    private protected int ToLogicalHere(int physical) => DpiUtil.ToLogical(physical, SelfScale);

    private IntPtr HandleResize(IntPtr lParam)
    {
        _width = ToLogicalHere(LowWord(lParam));
        _height = ToLogicalHere(HighWord(lParam));
        OnResize();
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseMove(IntPtr lParam)
    {
        int x = ToLogicalHere(LowWord(lParam));
        int y = ToLogicalHere(HighWord(lParam));

        if (!_trackingMouse)
        {
            var tme = new TRACKMOUSEEVENT
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<TRACKMOUSEEVENT>(),
                dwFlags = NativeConstants.TME_LEAVE,
                hwndTrack = Handle,
            };
            NativeMethods.TrackMouseEvent(ref tme);
            _trackingMouse = true;
        }

        if (!IsHovered)
        {
            IsHovered = true;
            OnMouseEnter();
        }

        OnMouseMove(x, y);
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseLeave()
    {
        _trackingMouse = false;
        IsHovered = false;

        if (IsPressed)
        {
            IsPressed = false;
        }

        OnMouseLeave();
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseDown(MouseButton button, IntPtr lParam)
    {
        int x = ToLogicalHere(LowWord(lParam));
        int y = ToLogicalHere(HighWord(lParam));
        IsPressed = true;
        OnMouseDown(button, x, y);
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseUp(MouseButton button, IntPtr lParam)
    {
        int x = ToLogicalHere(LowWord(lParam));
        int y = ToLogicalHere(HighWord(lParam));
        bool wasPressed = IsPressed;
        IsPressed = false;
        OnMouseUp(button, x, y);

        if (wasPressed && button == MouseButton.Left)
            OnClick();

        return IntPtr.Zero;
    }

    private IntPtr HandleGotFocus()
    {
        IsFocused = true;
        OnGotFocus();
        return IntPtr.Zero;
    }

    private IntPtr HandleLostFocus()
    {
        IsFocused = false;
        IsFocusVisible = false;
        OnLostFocus();
        return IntPtr.Zero;
    }

    private IntPtr HandleKeyDown(nint wParam, IntPtr lParam)
    {
        OnKeyDown((int)wParam);
        return IntPtr.Zero;
    }

    private IntPtr HandleKeyUp(nint wParam, IntPtr lParam)
    {
        OnKeyUp((int)wParam);
        return IntPtr.Zero;
    }

    private IntPtr HandleCharMsg(nint wParam)
    {
        OnChar((char)(int)wParam);
        return IntPtr.Zero;
    }

    private IntPtr HandleDpiChanged(IntPtr wParam, IntPtr lParam)
    {
        int newDpi = HighWord(wParam);
        OnDpiChanged(newDpi);
        return IntPtr.Zero;
    }

    /// <summary>
    /// HWND-mode wheel dispatch. An <see cref="IScrollable"/> control (ListBox, etc.) scrolls
    /// itself first; only when it doesn't consume the wheel — wrong axis, or already at its
    /// travel limit — does the event bubble to an enclosing ScrollViewer. In visual-node mode
    /// the Window routes the wheel through <see cref="IScrollable.HandleScroll"/> directly, so
    /// this path runs only when the control owns its own HWND. Controls that need bespoke wheel
    /// behaviour (TreeView, DataGrid) override <see cref="HandleMessage"/> instead.
    /// </summary>
    private IntPtr HandleWheelMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (this is IScrollable scrollable)
        {
            int delta = HighWord(wParam);
            bool horizontal = msg == NativeConstants.WM_MOUSEHWHEEL || (LowWord(wParam) & NativeConstants.MK_SHIFT) != 0;
            if (scrollable.HandleScroll(delta, horizontal))
                return IntPtr.Zero;
        }
        return BubbleToParent(msg, wParam, lParam);
    }

    /// <summary>
    /// Bubble a message up the Control parent chain until a handler processes it.
    /// Used for WM_MOUSEWHEEL so nested ScrollViewers receive scroll events.
    /// </summary>
    private IntPtr BubbleToParent(uint msg, IntPtr wParam, IntPtr lParam)
    {
        var current = Parent;
        while (current is not null)
        {
            // If parent is a ScrollViewer, let it handle the wheel
            if (current is ScrollViewer)
                return current.HandleMessage(msg, wParam, lParam);
            current = current.Parent;
        }
        // No ScrollViewer parent found — pass to DefWindowProc
        return NativeMethods.DefWindowProcW(Handle, msg, wParam, lParam);
    }

    private IntPtr HandleSetCursor(IntPtr lParam)
    {
        // Only override cursor in client area (HTCLIENT = 1).
        // Let Windows handle non-client areas (borders, title bar) for resize cursors.
        int hitTest = (short)(lParam.ToInt64() & 0xFFFF);
        if (hitTest != NativeConstants.HTCLIENT)
            return NativeMethods.DefWindowProcW(Handle, NativeConstants.WM_SETCURSOR, Handle, lParam);

        NativeMethods.SetCursor(ResolveClientCursorHandle());
        return (IntPtr)1;
    }

    /// <summary>
    /// The HCURSOR the per-HWND WM_SETCURSOR path applies over this control's client area: the same
    /// resolution the retained-mode window runs, so directional, No, None and custom cursors work
    /// for HWND-hosted controls too. Arrow is loaded rather than deferred, as the old switch did,
    /// because a child HWND's class cursor is not guaranteed to be one.
    /// </summary>
    internal IntPtr ResolveClientCursorHandle()
    {
        var resolution = Window.ResolveCursorTarget(NativeConstants.HTCLIENT, hasTitleBar: false, Cursor, CustomCursor?.Handle);
        return resolution.CustomHandle ?? Window.StockCursorHandle(resolution.StockId ?? NativeConstants.IDC_ARROW);
    }

    // ── Virtual event methods ──

    /// <summary>
    /// HWND-mode paint entry (called from a per-control WM_PAINT). The default
    /// routes through <see cref="VisualTreeRenderer.Render"/> so an HWND-backed
    /// control paints with the same 8-step box-model pipeline as a retained-
    /// mode visual node: opacity → shadows → background → border → OnPaintContent
    /// → children → OnPaintForeground → focus ring → pop. Controls only need to
    /// override when they have a fundamentally different paint strategy
    /// (offscreen native subclasses, ID2D1HwndRenderTarget management, etc.).
    /// </summary>
    protected internal virtual void OnPaint(PaintEventArgs e)
    {
        if (!UsesBoxModel)
            return;
        VisualTreeRenderer.Render(this, e.Context, e.ClipBounds.Width, e.ClipBounds.Height);
    }

    protected internal virtual void OnResize() { }

    protected internal virtual void OnMouseEnter()
    {
        MouseEntered?.Invoke();
    }

    /// <summary>
    /// The mouse capture this control held was taken away by something outside the framework — an
    /// alt-tab, another application, a foreign window. A control that drags must unwind here: the
    /// pointer-up that would normally finish the gesture is never coming.
    /// </summary>
    protected internal virtual void OnMouseCaptureLost() { }

    protected internal virtual void OnMouseLeave()
    {
        MouseExited?.Invoke();
    }

    /// <summary>
    /// Shift, Ctrl or Alt went down or up while the pointer was over this control or one of its descendants,
    /// whatever holds keyboard focus. Default no-op. For a control whose cursor or hover feedback depends on the
    /// held keys; the key itself still goes wherever it went before.
    /// </summary>
    protected internal virtual void OnModifierKeysChanged() { }

    protected internal virtual void OnMouseMove(int x, int y) { }

    protected internal virtual void OnMouseDown(MouseButton button, int x, int y) { }

    protected internal virtual void OnMouseUp(MouseButton button, int x, int y) { }

    /// <summary>
    /// True only while <see cref="OnMouseUp"/> runs for a release the router hands this control although the pointer
    /// is over another control (the press armed this control, or it holds capture). A right-click handler raises only
    /// when this is false; left clicks are already filtered by the router.
    /// </summary>
    protected bool ReleaseLandedOutside { get; private set; }

    internal void DispatchMouseUp(MouseButton button, int x, int y, bool landedOutside)
    {
        ReleaseLandedOutside = landedOutside;
        try
        {
            OnMouseUp(button, x, y);
        }
        finally
        {
            ReleaseLandedOutside = false;
        }
    }

    /// <summary>Test seam: runs <see cref="OnMouseUp"/> as the router would for a release that landed inside or outside.</summary>
    protected void MouseUpForTest(MouseButton button, int x, int y, bool landedOutside) =>
        DispatchMouseUp(button, x, y, landedOutside);

    /// <summary>Double-click on this control; fired in addition to a plain <see cref="OnMouseDown"/>. FX-04.</summary>
    protected internal virtual void OnMouseDoubleClick(MouseButton button, int x, int y) { }

    /// <summary>Wheel handler offered before the internal scroll walk; return true to consume. FX-03.</summary>
    protected internal virtual bool OnMouseWheel(in MouseWheelInput e) => false;

    /// <summary>
    /// Fallback for <see cref="HasMouseCapture"/> when no router is reachable (no owner window yet, or
    /// one without a real HWND), so a consumer that captures before this control is attached still reads
    /// a consistent state back instead of the request silently vanishing.
    /// </summary>
    private bool _captureRequestedWithoutRouter;

    /// <summary>Capture all mouse input to this control (drag operations). FX-02.</summary>
    public void CaptureMouse()
    {
        if ((OwnerWindow ?? FindOwnerWindow())?.InputRouter is { } router)
            router.Capture(this);
        else
            _captureRequestedWithoutRouter = true;
    }

    /// <summary>Release a capture taken by <see cref="CaptureMouse"/>.</summary>
    public void ReleaseMouseCapture()
    {
        _captureRequestedWithoutRouter = false;
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
    }

    /// <summary>True while this control holds the mouse capture.</summary>
    public bool HasMouseCapture =>
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter is { } router
            ? router.IsCapturedBy(this)
            : _captureRequestedWithoutRouter;

    protected internal virtual void OnClick()
    {
        Click?.Invoke();
    }

    protected internal virtual void OnGotFocus() { }

    protected internal virtual void OnLostFocus() { }

    /// <summary>Win32 VK_RETURN / VK_SPACE — the two keys the base activation contract below listens
    /// for. Protected so a per-control <see cref="OnKeyDown"/> override that needs to recognize the
    /// same keys (e.g. to pre-arm control-specific state before delegating to <c>base.OnKeyDown</c>)
    /// reuses these instead of re-declaring the literals.</summary>
    protected const int VkReturn = 0x0D;
    protected const int VkSpace = 0x20;

    /// <summary>
    /// Opt-in: when true, <see cref="OnKeyDown"/> fires <see cref="OnClick"/> immediately on
    /// VK_RETURN. Most focusable action controls want this (Button, Toggle, ToggleSwitch); a few
    /// don't — e.g. <see cref="CheckBox"/>, where selection.md reserves Enter for form submission
    /// and only Space toggles.
    /// </summary>
    protected virtual bool ActivatesOnEnter => false;

    /// <summary>
    /// Opt-in: when true, VK_SPACE arms on key-down (<see cref="IsPressed"/> shows the held state,
    /// no fire yet) and fires <see cref="OnClick"/> on the matching key-up — the platform convention
    /// for buttons/toggles/checkboxes, distinct from Enter's immediate fire-on-down.
    /// </summary>
    protected virtual bool ActivatesOnSpace => false;

    private bool _keyActivationArmed;

    /// <summary>
    /// True while an <see cref="ActivatesOnSpace"/> key-down is armed, waiting for its key-up (or a
    /// cancelling Esc). Read by <see cref="Core.InputRouter"/> so an in-progress keyboard activation
    /// takes precedence over Esc's overlay-dismissal stack — an armed press owns the next Esc.
    /// </summary>
    internal bool IsKeyActivationArmed => _keyActivationArmed;

    /// <summary>
    /// Cancel an armed Space activation without firing <see cref="OnClick"/> — called by
    /// <see cref="Core.InputRouter"/>'s Esc-disarm path. A no-op when nothing is armed.
    /// </summary>
    internal void CancelKeyActivation()
    {
        _keyActivationArmed = false;
        IsPressed = false; // setter rebuilds the cached box style itself (PressOut tempo), not just a repaint
    }

    /// <summary>
    /// A key was pressed while this control had focus (Win32 <c>WM_KEYDOWN</c>). Return
    /// <c>true</c> if the control consumed the key — this stops <see cref="Core.InputRouter"/>'s
    /// ancestor-bubbling walk; the default lets the key continue to <see cref="Parent"/> unless it
    /// matches the base <see cref="ActivatesOnEnter"/>/<see cref="ActivatesOnSpace"/> opt-in below.
    /// </summary>
    protected internal virtual bool OnKeyDown(int keyCode)
    {
        if (keyCode == VkReturn && ActivatesOnEnter)
        {
            OnClick();
            return true;
        }
        if (keyCode == VkSpace && ActivatesOnSpace)
        {
            // A held Space repeats WM_KEYDOWN — re-arming is idempotent (OnClick only ever fires
            // once, on the eventual key-up), so no repeat tracking is needed here.
            _keyActivationArmed = true;
            IsPressed = true; // setter arms the PressIn (instant) fill — same frame as the key-down
            return true;
        }
        return false;
    }

    /// <summary>
    /// Test hook for hosts in other assemblies: routes a key-down as the window's router routes one from a focused
    /// control, running <c>InputRouter.BubbleKeyDown</c>. Returns whether a control consumed the key.
    /// </summary>
    public bool KeyDownForHostTest(int keyCode) => InputRouter.BubbleKeyDown(this, keyCode);

    /// <summary>
    /// A key was released while this control had focus (Win32 <c>WM_KEYUP</c>). Fires
    /// <see cref="OnClick"/> and disarms when this settles an <see cref="ActivatesOnSpace"/> press
    /// armed by <see cref="OnKeyDown"/>.
    /// </summary>
    protected internal virtual void OnKeyUp(int keyCode)
    {
        if (keyCode == VkSpace && _keyActivationArmed)
        {
            _keyActivationArmed = false;
            IsPressed = false; // setter starts the PressOut (90ms) fade
            OnClick();
        }
    }

    /// <summary>
    /// When <c>true</c>, a plain Tab pressed while this control has focus is delivered to
    /// <see cref="OnKeyDown"/> (e.g. to insert indentation) instead of moving focus to the next
    /// control. Shift+Tab is claimed too unless <see cref="WantsShiftTabKey"/> says otherwise.
    /// Defaults to <c>false</c>.
    /// </summary>
    protected internal virtual bool WantsTabKey => false;

    /// <summary>
    /// When <c>true</c>, Shift+Tab pressed while this control has focus is delivered to <see cref="OnKeyDown"/>
    /// instead of moving focus back. Defaults to <see cref="WantsTabKey"/>, so a control that keeps Tab keeps
    /// Shift+Tab as well unless it overrides this — a canvas that toggles chrome on Tab returns false here so
    /// Shift+Tab still leaves it.
    /// </summary>
    protected internal virtual bool WantsShiftTabKey => WantsTabKey;

    /// <summary>
    /// Whether the user types into this control, as into a text field. In a window styled <c>WS_EX_NOACTIVATE</c>, which
    /// otherwise leaves the keyboard with the window in front, a press on such a control activates the window, because
    /// the keys would go to the other window. A control that puts what <see cref="OnChar"/> brings into its own value
    /// returns true; a list that only searches by it, or a button that answers to Space, does not. A read-only
    /// <see cref="TextBox"/> or <see cref="CodeDisplay"/> still returns true, because copying its text needs the
    /// keyboard; a read-only <see cref="ComboBox"/> does not. Defaults to <see cref="CapturesNativeInput"/>.
    /// </summary>
    protected internal virtual bool TakesTextInput => CapturesNativeInput;

    /// <summary>
    /// True while this control records raw keys (a listening HotkeyInput). The input router then hands it
    /// every key before its own Escape, Tab, Apps-key and menu handling, and the window skips its
    /// shortcut hooks and Alt menu handling, so a shortcut can be recorded instead of run. A key its
    /// <see cref="OnKeyDown"/> leaves unhandled goes no further: the router does not bubble it to the ancestors.
    /// </summary>
    internal virtual bool YieldsPreviewChords => false;

    /// <summary>Called on the focused yielding control when its window loses activation, which ends recording.</summary>
    internal virtual void OnYieldInterrupted() { }

    /// <summary>
    /// A translated character was typed while this control had focus (Win32 <c>WM_CHAR</c>).
    /// <paramref name="c"/> may be a control character (e.g. backspace, carriage return); editable
    /// controls typically insert printable characters here and handle editing keys in <see cref="OnKeyDown"/>.
    /// </summary>
    protected internal virtual void OnChar(char c) { }

    /// <summary>
    /// The app zoom applied to the window this control lives in has changed. Only zoom raises this —
    /// the <c>WM_DPICHANGED</c> arm adopts a monitor's scale without walking the tree. Layout is re-run
    /// by the window right after this, so an override is for state that layout will not rebuild:
    /// cached pixel-sized rasters, and anything anchored to a position that the new scale invalidates.
    /// </summary>
    protected internal virtual void OnUiScaleChanged() { }

    // Beside the controls, not in a field of each: almost none has a binding, and every control would pay for the field.
    private static readonly ConditionalWeakTable<Control, List<Action<ThemeTokens>>> TokenBindings = new();

    /// <summary>
    /// Runs <paramref name="apply"/> with the active tokens now, and again after each theme change once this control and
    /// everything in it have taken the new tokens up; the window then lays out once. For a padding, margin, gap, width or
    /// height read from the tokens: one that is only assigned when a view is built keeps the density it was built at.
    /// </summary>
    /// <remarks>
    /// <paramref name="apply"/> only assigns sizes; it may not add or remove controls. A window, a popover and a
    /// <see cref="NotificationBanner"/> are refused: they own a window handle and take the change from
    /// <see cref="ThemeManager.TokensChanged"/>, so bind a control inside them. A control hosted in a
    /// <see cref="ListBox"/> row or a <see cref="TreeView"/> node is not reached by a change. A control in no window runs
    /// <paramref name="apply"/> when it is next attached or its popover opens, not at the change.
    /// </remarks>
    /// <exception cref="NotSupportedException">The control owns a window handle.</exception>
    public void BindTokens(Action<ThemeTokens> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (this is Window or Popover or NotificationBanner)
            throw new NotSupportedException($"A {GetType().Name} takes a theme change itself: bind a control inside it.");
        TokenBindings.GetOrCreateValue(this).Add(apply);
        apply(ThemeManager.Current);
    }

    /// <summary>
    /// Runs what <see cref="BindTokens"/> took. A walk that calls <see cref="OnThemeChanged"/> runs it once the control's
    /// subtree is done.
    /// </summary>
    internal void RunTokenBindings()
    {
        if (!TokenBindings.TryGetValue(this, out var bindings))
            return;
        foreach (var apply in bindings)
            apply(ThemeManager.Current);
    }

    protected internal virtual void OnThemeChanged()
    {
        _themeGeneration = ThemeManager.Generation;
        if (UsesBoxModel)
            InvalidateBoxStyle(animate: false);
        // Always repaint. Foreground/text colours are read from the live tokens
        // at paint time, and InvalidateBoxStyle short-circuits when the computed
        // box style is unchanged (e.g. a control with a constant ComputeBoxStyle,
        // like Popover) — without this, such controls keep their stale frame.
        Invalidate();
    }

    protected internal virtual void OnDpiChanged(int newDpi) { }

    // ── Layout ──

    public ILayoutManager? Layout { get; set; }

    /// <summary>
    /// Optional transform applied to this control's children when the visual tree
    /// is painted, and inverted during hit-testing so input still lands correctly.
    /// Null (the default) for every control except scaling containers such as
    /// <c>Viewbox</c>.
    /// </summary>
    internal virtual ChildRenderTransform? GetChildRenderTransform() => null;

    /// <summary>
    /// Lets a container claim a sub-region of itself ahead of its children during
    /// hit-testing. An overlay scrollbar strip paints above full-width content, so
    /// input in the strip must reach the scrolling host rather than the child
    /// underneath it.
    /// </summary>
    internal virtual bool ClaimsHitTestPoint(int x, int y) => false;

    /// <remarks>
    /// Reads the AUTHORED size, never <see cref="Width"/>/<see cref="Height"/>. Those are overwritten
    /// by <see cref="ArrangeOverride"/>, so reading them here would feed the previous arrangement back
    /// in as this pass's desired size — and a control stretched by its parent (a Left/Right child of
    /// <see cref="Layout.DockLayout"/>, say) would lose the size its author set, permanently.
    /// </remarks>
    public virtual Size MeasureOverride(Size available) =>
        new(_explicitWidth ? _authoredWidth : 0, _explicitHeight ? _authoredHeight : 0);

    /// <summary>
    /// The public measure entry point — every layout path calls this instead of <see cref="MeasureOverride"/>
    /// directly. Clamps the virtual result to <see cref="MinWidth"/>/<see cref="MaxWidth"/>/
    /// <see cref="MinHeight"/>/<see cref="MaxHeight"/> per axis — max applied first, then min, so an
    /// inverted range (min above max) resolves to min (§13.1/§13.7). Applies over an explicit Width/Height
    /// too: Min/Max clamp the measured RESULT, not just the hug path.
    /// </summary>
    public Size Measure(Size available)
    {
        var size = MeasureOverride(available);
        return new Size(ClampAxis(size.Width, _minWidth, _maxWidth), ClampAxis(size.Height, _minHeight, _maxHeight));
    }

    private static int ClampAxis(int value, int min, int max)
    {
        if (max > 0)
            value = Math.Min(value, max);
        if (min > 0)
            value = Math.Max(value, min);
        return value;
    }

    /// <summary>Update position only (no size change, no layout). Used by ScrollViewer for fast repositioning.</summary>
    internal void SetPositionOnly(int x, int y)
    {
        _x = x;
        _y = y;
    }

    /// <summary>
    /// Updates the arranged bounds of a retained visual node without asking the render host to
    /// repaint for every individual axis. A parent that repositions a whole visual layer (such as
    /// <c>NodeGraph</c> during a pan or zoom) calls this for each child and invalidates itself once
    /// after the batch. HWND-backed controls keep the normal <see cref="ArrangeOverride"/> path,
    /// since their bounds must be forwarded to Win32 immediately.
    /// </summary>
    internal void SetVisualBoundsSilently(int x, int y, int width, int height)
    {
        if (!IsVisualNode)
        {
            ArrangeOverride(new Rectangle(x, y, width, height));
            return;
        }

        _x = x;
        _y = y;
        _width = width;
        _height = height;
    }

    public virtual void ArrangeOverride(Rectangle bounds)
    {
        _x = bounds.X;
        _y = bounds.Y;
        _width = bounds.Width;
        _height = bounds.Height;

        if (IsVisualNode)
        {
            // Visual-node mode: no WM_SIZE to trigger layout, so do it here
            if (this is ContainerControl cc)
                cc.PerformLayout();
        }
        else if (Handle != IntPtr.Zero)
        {
            // HWND mode: MoveWindow sends WM_SIZE which triggers OnResize → PerformLayout.
            // The arranged bounds are logical; MoveWindow takes physical pixels.
            var (px, py, pw, ph) = DpiUtil.ToPhysicalBounds(_x, _y, _width, _height, BoundsScale);
            NativeMethods.MoveWindow(Handle, px, py, pw, ph, true);
        }
    }

    /// <summary>
    /// Test hook for hosts in other assemblies: lays this tree out with no window, as retained mode does. Marks it
    /// visual (<c>ContainerControl.PropagateVisualMode</c> for a container), then runs
    /// <see cref="Measure"/> and <see cref="ArrangeOverride"/> over <c>width</c> by <c>height</c>.
    /// </summary>
    public void LayOutForHostTest(int width, int height)
    {
        IsVisualNode = true;
        if (this is ContainerControl container)
            ContainerControl.PropagateVisualMode(container);
        Measure(new Size(width, height));
        ArrangeOverride(new Rectangle(0, 0, width, height));
    }

    /// <summary>
    /// Test hook for hosts in other assemblies: paints this detached tree, laid out by
    /// <see cref="LayOutForHostTest"/>, into <paramref name="context"/> as the window's
    /// <c>VisualTreeRenderer</c> does.
    /// </summary>
    public void RenderForHostTest(IDrawingContext context, int width, int height) =>
        VisualTreeRenderer.Render(this, context, width, height);

    // ── Rendering helpers ──

    /// <summary>
    /// Test seam: how many times <see cref="Invalidate()"/> has run on this control. A repaint request has no other
    /// observable without a live HWND, so this is what lets a test pin that a paint-only setter repaints.
    /// </summary>
    internal int InvalidateCountForTest { get; private set; }

    public void Invalidate()
    {
        InvalidateCountForTest++;
        if (IsVisualNode)
        {
            InvalidateVisualNode();
        }
        else if (Handle != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
        }
    }

    /// <summary>
    /// Repaints only <paramref name="localBounds"/> (local logical coordinates), rounded outward to whole pixels and
    /// clipped to this control's box and its clipping ancestors, with no overscan. Escalates to the whole window where
    /// <see cref="Invalidate()"/> does; an empty result invalidates nothing.
    /// </summary>
    public void Invalidate(RectangleF localBounds)
    {
        InvalidateCountForTest++;
        var left = Math.Max(0, (int)MathF.Floor(localBounds.Left));
        var top = Math.Max(0, (int)MathF.Floor(localBounds.Top));
        var right = Math.Min(Width, (int)MathF.Ceiling(localBounds.Right));
        var bottom = Math.Min(Height, (int)MathF.Ceiling(localBounds.Bottom));
        if (right <= left || bottom <= top)
            return;

        if (IsVisualNode)
        {
            InvalidateVisualNode(new Rectangle(left, top, right - left, bottom - top));
        }
        else if (Handle != IntPtr.Zero)
        {
            var rect = new RECT(left, top, right, bottom);
            unsafe
            {
                NativeMethods.InvalidateRect(Handle, (IntPtr)(&rect), false);
            }
        }
    }

    /// <summary>
    /// Walk up to the nearest render host (the closest non-visual-node ancestor)
    /// and re-run its layout. A visual node's own Invalidate() only repaints; it
    /// never re-measures, so a changed desired size would otherwise never reach
    /// the parent layout or the scroll range.
    /// </summary>
    [ThreadStatic]
    private static int _responsiveDepth;

    /// <summary>
    /// True while the responsive engine is assigning resolved values. Both relayout triggers are
    /// suppressed for the duration: <see cref="RequestHostLayout"/> would re-enter the very layout
    /// pass doing the resolving, and <see cref="UpdateBounds"/>'s MoveWindow would send a synchronous
    /// WM_SIZE. The arrange that follows in the same pass sets the real bounds, so nothing is lost.
    /// </summary>
    internal static bool IsResolvingResponsive => _responsiveDepth > 0;

    internal static void BeginResponsiveResolve() => _responsiveDepth++;

    internal static void EndResponsiveResolve()
    {
        if (_responsiveDepth > 0)
            _responsiveDepth--;
    }

    [ThreadStatic]
    private static int _hostLayoutBatchDepth;

    [ThreadStatic]
    private static List<ContainerControl>? _batchedHosts;

    /// <summary>
    /// Runs <paramref name="body"/> with host layouts coalesced. The layouts controls request of their render host while
    /// the body runs (a <see cref="Visible"/> flip, a changed desired size, a theme change) are held back, and when the
    /// outermost batch ends each distinct host that was asked is laid out once, in the order first asked. Without it, a
    /// change that touches many controls of one window, such as showing one page and hiding another, or a tree-wide
    /// pass such as theme propagation, lays the window out once per control. Inside the body, sizes are still those of
    /// the last layout. Batches nest: an inner batch's hosts wait for the outermost one. The held layouts run even when
    /// the body throws, before the exception leaves this method. Call it on the UI thread; each thread batches its own
    /// requests.
    /// </summary>
    /// <param name="body">The changes to make with their host layouts coalesced.</param>
    public static void BatchHostLayouts(Action body)
    {
        _hostLayoutBatchDepth++;
        try
        {
            body();
        }
        finally
        {
            if (--_hostLayoutBatchDepth == 0 && _batchedHosts is { Count: > 0 } hosts)
            {
                var pending = hosts.ToArray();
                hosts.Clear();
                foreach (var host in pending)
                {
                    using (FrameTimer.EnterLayout(host))
                        host.PerformLayout();
                    PendingHostLayout.Clear(host);
                }
            }
        }
    }

    /// <summary>Lays <paramref name="host"/> out now, or once at the end of the current <see cref="BatchHostLayouts"/>.</summary>
    public static void LayoutHost(ContainerControl host)
    {
        if (_hostLayoutBatchDepth == 0)
        {
            using (FrameTimer.EnterLayout(host))
                host.PerformLayout();
            PendingHostLayout.Clear(host);
            return;
        }
        var hosts = _batchedHosts ??= [];
        if (!hosts.Contains(host))
            hosts.Add(host);
    }

    protected void RequestHostLayout()
    {
        if (IsResolvingResponsive)
            return;

        Control? current = Parent;
        while (current is not null)
        {
            if (!current.IsVisualNode)
            {
                if (current is ContainerControl host)
                    LayoutHost(host);
                return;
            }
            current = current.Parent;
        }
        if (OwnerWindow is { } window)
            LayoutHost(window);
    }

    /// <summary>
    /// True when the control and everything it lies in is <see cref="Visible"/>: false on a page that is hidden, where
    /// an animation has nobody to play for.
    /// </summary>
    public bool IsShownInWindow
    {
        get
        {
            for (Control? control = this; control is not null and not Window; control = control.Parent)
            {
                if (!control.Visible)
                    return false;
            }

            return true;
        }
    }

    /// <summary>The active theme's tokens.</summary>
    protected static ThemeTokens Tokens => ThemeManager.Current;

    /// <summary>
    /// True when an ancestor overlay is currently playing its enter transition. A control whose
    /// entrance animation arms on first paint or first arrange should snap to its settled state
    /// instead, so the overlay reads as one composited motion rather than several.
    /// </summary>
    internal bool IsInsideEnteringOverlay()
    {
        // Keep walking past a settled overlay rather than answering from the nearest one: a popover
        // opened over a still-entering dialog is itself settled, but its content is inside the
        // dialog's motion all the same.
        for (var node = Parent; node is not null; node = node.Parent)
        {
            if (node is IOverlayHost { IsEnterInProgress: true })
                return true;
        }
        return false;
    }

    // ── Theme helpers ──

    protected static Color ResolveColor(ThemeColor tc) =>
        tc switch
        {
            ThemeColor.Primary => Tokens.Primary.Base,
            ThemeColor.Destructive => Tokens.Destructive.Base,
            ThemeColor.Success => Tokens.Success.Base,
            ThemeColor.Warning => Tokens.Warning.Base,
            ThemeColor.Muted => Tokens.ForegroundMuted,
            ThemeColor.Subtle => Tokens.ForegroundSubtle,
            _ => Tokens.Foreground,
        };

    /// <summary>The full rest/hover/pressed/on-color ladder for the semantic ThemeColors that have one
    /// (Primary/Destructive/Success/Warning). Null for Default/Muted/Subtle — those are single foreground
    /// tokens with no chrome ladder, so a colour-tinted chrome falls back to its neutral rendering.</summary>
    protected static ColorSet? ResolveColorSet(ThemeColor tc) =>
        tc switch
        {
            ThemeColor.Primary => Tokens.Primary,
            ThemeColor.Destructive => Tokens.Destructive,
            ThemeColor.Success => Tokens.Success,
            ThemeColor.Warning => Tokens.Warning,
            _ => null,
        };

    protected static float ResolveFontSize(FontSize fs) =>
        fs switch
        {
            FontSize.Sm => Tokens.FontSizeSm,
            FontSize.Lg => Tokens.FontSizeLg,
            FontSize.Xl => Tokens.FontSizeXl,
            FontSize.Caption => Tokens.FontSizeCaption,
            FontSize.Small => Tokens.FontSizeSmall,
            FontSize.Body => Tokens.FontSizeBody,
            FontSize.Emphasis => Tokens.FontSizeEmphasis,
            FontSize.Title => Tokens.FontSizeTitle,
            FontSize.Heading => Tokens.FontSizeHeading,
            FontSize.Display => Tokens.FontSizeDisplay,
            _ => Tokens.FontSizeMd,
        };

    // ── Win32 helpers ──

    /// <summary>
    /// The scale this control converts its OWN bounds and its own window messages with.
    ///
    /// <para>The owner window's applied scale rather than <see cref="DpiUtil.ScaleFor"/>, which reads
    /// the process-wide REQUESTED zoom: a window holding a zoom change for a drag has not adopted it
    /// yet, and a child placed from the requested factor would be sized for a scale its window is not
    /// drawing at.</para>
    ///
    /// <para>Only for a control with a parent. A parentless one either IS a window or owns a top-level
    /// popup window, and such a popup can sit on a different monitor from the window that owns it —
    /// it takes that window as its <see cref="OwnerWindow"/> but never its scale.</para>
    /// </summary>
    private protected float SelfScale =>
        Parent is not null ? OwnerWindow?.DpiScale ?? DpiUtil.ScaleFor(Handle) : DpiUtil.ScaleFor(Handle);

    /// <summary>The scale that turns this control's logical bounds into the physical rect
    /// <see cref="UpdateBounds"/> moves its HWND to. A child HWND is content (UI scale); <see cref="Window"/>
    /// overrides it for top-level desktop sizing.</summary>
    internal virtual float BoundsScale => SelfScale;

    internal float BoundsScaleForTest => BoundsScale;

    private void UpdateBounds()
    {
        if (IsResolvingResponsive)
            return;

        if (IsVisualNode)
            InvalidateHostWhole();
        else if (Handle != IntPtr.Zero)
        {
            var (x, y, w, h) = DpiUtil.ToPhysicalBounds(_x, _y, _width, _height, BoundsScale);
            NativeMethods.MoveWindow(Handle, x, y, w, h, true);
        }
    }

    /// <summary>
    /// Record a new logical size without touching the HWND. For a top-level control that owns its own
    /// placement in screen coordinates: the <see cref="Width"/>/<see cref="Height"/> setters move the
    /// window to <c>_x</c>/<c>_y</c>, which such a control never writes, so a resize through them
    /// would teleport it to the screen origin.
    /// </summary>
    private protected void SetLogicalSizeWithoutBoundsUpdate(int width, int height)
    {
        _width = width;
        _height = height;
    }

    /// <summary>What a control's last invalidation dirtied, in window client coordinates.</summary>
    public readonly record struct InvalidationForHostTest(int X, int Y, int Width, int Height, bool WholeWindow);

    /// <summary>
    /// Host test seam: the rectangle this control's last invalidation dirtied in window client
    /// coordinates, or <see cref="InvalidationForHostTest.WholeWindow"/> when it repainted the whole
    /// window; null before any invalidation reached a window.
    /// </summary>
    public InvalidationForHostTest? LastInvalidationForHostTest { get; private set; }

    /// <summary>The overscan the renderer last painted this node's box model with.</summary>
    internal PartialRepaint.Overscan LastPaintedOverscan { get; set; }

    /// <summary>The box, in the parent's coordinates, the renderer last painted this node's box model at.</summary>
    internal Rectangle? LastPaintedBox { get; private set; }

    internal void RecordPaintedBox(Rectangle box)
    {
        LastPaintedBox = box;
        // The paint covered every pending dirty rectangle, the last dirtied box included.
        _lastDirtiedBox = null;
    }

    private PartialRepaint.Overscan _lastDirtiedOverscan;
    private Rectangle? _lastDirtiedBox;

    /// <summary>
    /// When true, any invalidation of this control or a descendant repaints the whole window: for a
    /// control whose painting reaches where its box and overscan cannot say.
    /// </summary>
    protected virtual bool InvalidatesWholeWindow => false;

    internal bool PaintsBeyondOverscan => InvalidatesWholeWindow;

    /// <summary>
    /// Repaint the whole window hosting this control (its nearest non-visual ancestor, the walk
    /// starting here); any other HWND host repaints itself whole.
    /// </summary>
    private protected void InvalidateHostWhole()
    {
        Control? host = this;
        while (host is { IsVisualNode: true })
            host = host.Parent;

        if (host is Window window)
            window.InvalidateVisual();
        else
            InvalidateRenderHost();
        if (host is not null)
            LastInvalidationForHostTest = new InvalidationForHostTest(0, 0, 0, 0, WholeWindow: true);
    }

    /// <summary>
    /// Rebuilds the cached box style when state <see cref="ComputeBoxStyle"/> read has changed without a
    /// notification (a plain list's contents). Runs before an invalidation and before each paint reads the style.
    /// </summary>
    internal virtual void SyncBoxStyleToState() { }

    private void InvalidateVisualNode(Rectangle? local = null)
    {
        SyncBoxStyleToState();
        bool wholeWindow = false;
        Control? host = this;
        while (host is { IsVisualNode: true })
        {
            // Effect space: a transform or effect moves pixels where the box geometry cannot follow.
            if (host is IVisualEffect || host.GetChildRenderTransform() is not null || host.InvalidatesWholeWindow)
                wholeWindow = true;
            host = host.Parent;
        }

        if (host is not Window window)
        {
            InvalidateRenderHost();
            if (host is not null)
                LastInvalidationForHostTest = new InvalidationForHostTest(0, 0, 0, 0, WholeWindow: true);
            return;
        }

        if (wholeWindow || !PartialRepaint.Enabled || window.LastPaintDrewBlur)
        {
            window.InvalidateVisual();
            LastInvalidationForHostTest = new InvalidationForHostTest(0, 0, 0, 0, WholeWindow: true);
            return;
        }

        if (
            (
                local is { } part
                    ? ToWindow(window, part.X + X, part.Y + Y, part.Right + X, part.Bottom + Y)
                    : ComputeDirtyExtent(window)
            ) is
            { } extent
        )
        {
            window.InvalidateRegion(extent);
            LastInvalidationForHostTest = new InvalidationForHostTest(extent.X, extent.Y, extent.Width, extent.Height, false);
        }
    }

    /// <summary>
    /// The union of this node's current, last dirtied and last painted box, inflated by the larger of
    /// its current, last dirtied and last painted overscan, in <paramref name="window"/>'s coordinates
    /// and cut to every clipping ancestor; null when nothing of it can be on screen.
    /// </summary>
    private Rectangle? ComputeDirtyExtent(Window window)
    {
        var current = PartialRepaint.OverscanOf(CurrentBoxStyle);
        var overscan = PartialRepaint.Overscan.Max(
            PartialRepaint.Overscan.Max(current, _lastDirtiedOverscan),
            LastPaintedOverscan
        );
        // What this repaint leaves on screen is the current style's reach, not the maximum.
        _lastDirtiedOverscan = current;

        // A silent mover (SetPositionOnly) leaves the old box's pixels behind, so they are dirtied too.
        int left = X,
            top = Y,
            right = X + Width,
            bottom = Y + Height;
        foreach (var box in (ReadOnlySpan<Rectangle?>)[_lastDirtiedBox, LastPaintedBox])
        {
            if (box is not { } b)
                continue;
            left = Math.Min(left, b.X);
            top = Math.Min(top, b.Y);
            right = Math.Max(right, b.X + b.Width);
            bottom = Math.Max(bottom, b.Y + b.Height);
        }
        _lastDirtiedBox = new Rectangle(X, Y, Width, Height);

        left -= overscan.Left;
        top -= overscan.Top;
        right += overscan.Right;
        bottom += overscan.Bottom;
        return ToWindow(window, left, top, right, bottom);
    }

    // Carries a rectangle in the parent's coordinates to the window's, cut to every clipping ancestor; null when
    // nothing of it can be on screen.
    private Rectangle? ToWindow(Window window, int left, int top, int right, int bottom)
    {
        Control node = this;
        while (true)
        {
            var parent = node.Parent;
            if (parent is null)
                return null;
            if (ReferenceEquals(parent, window))
                break;
            if (!parent.Visible)
                return null;

            var style = parent.CurrentBoxStyle;
            if (style.ClipChildren)
            {
                var border = style.EffectiveBorderThickness;
                left = Math.Max(left, (int)MathF.Floor(border.Left));
                top = Math.Max(top, (int)MathF.Floor(border.Top));
                right = Math.Min(right, parent.Width - (int)MathF.Floor(border.Right));
                bottom = Math.Min(bottom, parent.Height - (int)MathF.Floor(border.Bottom));
            }
            left += parent.X;
            right += parent.X;
            top += parent.Y;
            bottom += parent.Y;
            node = parent;
        }

        if (right <= left || bottom <= top)
            return null;
        return new Rectangle(left, top, right - left, bottom - top);
    }

    private void InvalidateRenderHost()
    {
        Control? current = this;
        while (current is not null)
        {
            if (!current.IsVisualNode)
            {
                if (current.Handle != IntPtr.Zero)
                    NativeMethods.InvalidateRect(current.Handle, IntPtr.Zero, false);
                return;
            }
            current = current.Parent;
        }

        OwnerWindow?.InvalidateVisual();
    }

    /// <summary>
    /// Force the render host to repaint synchronously now (UpdateWindow flushes the pending
    /// invalid region as one WM_PAINT). WM_PAINT is the lowest-priority message, so during a
    /// continuous drag a stream of WM_MOUSEMOVE keeps it deferred and the visual lags the cursor;
    /// flushing here makes a drag track the pointer. Call after an invalidating size change.
    /// </summary>
    protected void UpdateRenderHostNow()
    {
        Control? current = this;
        while (current is not null)
        {
            if (!current.IsVisualNode)
            {
                if (current.Handle != IntPtr.Zero)
                    NativeMethods.UpdateWindow(current.Handle);
                return;
            }
            current = current.Parent;
        }

        if (OwnerWindow?.Handle is { } handle && handle != IntPtr.Zero)
            NativeMethods.UpdateWindow(handle);
    }

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));

    // ── Disposal ──

    private bool _disposed;

    /// <summary>True once <see cref="Dispose"/> has run. Public so a consumer that hands a page to a control
    /// can confirm the page was released.</summary>
    public bool IsDisposed => _disposed;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // Not left to OnDisposing(): three existing overrides (Animate, TextBox, Transition) don't
        // call base.OnDisposing(), so a cleanup placed there wouldn't run for every control. This
        // flag has no per-subclass state to release, so it belongs in the unconditional path instead
        // of depending on every override remembering to chain up — ContainerControl.DisposeTree already
        // nulls OwnerWindow/Parent before Dispose runs, so there is no router to delegate to here either.
        _captureRequestedWithoutRouter = false;
        OnDisposing();
        Binding.BindingExtensions.DisposeBindings(this);
        DestroyHandle();
        // Only controls that requested a native handle have a wrapper. Suppress its
        // finalizer so it cannot keep the disposed subtree alive for another collection.
        _nativeWindow?.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Called before the control is disposed. Override to release cached resources.</summary>
    protected virtual void OnDisposing() { }
}
