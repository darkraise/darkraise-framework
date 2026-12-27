namespace Darkraise.Win32UI.Controls;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A container that clips its content to the visible area and scrolls via the mouse wheel.
/// Uses a custom overlay scrollbar (invisible track, themed thumb) for seamless integration
/// with any background color in both light and dark themes.
/// </summary>
public class ScrollViewer : ContainerControl, IFrameTickable, IScrollable
{
    bool IScrollable.HandleScroll(int delta, bool horizontal) => HandleScroll(delta, horizontal);

    /// <summary>
    /// ScrollViewer is transparent — inherits parent's painted background.
    /// Without this, ContainerControl returns Tokens.SurfaceBase which is darker than the parent (e.g., a Card on the Raised surface).
    /// </summary>
    public override Color GetPaintedBackground() => GetInheritedBackground();

    /// <summary>Raised whenever the vertical scroll offset changes.</summary>
    public event Action? ScrollChanged;

    private int _contentHeight;
    private int _contentWidth;

    private readonly SmoothScroller _vScroller = new();
    private readonly SmoothScroller _hScroller = new();

    // Offset the children were last repositioned to. The smooth-scroll offset is now
    // time-based — it advances BETWEEN frame ticks, not within one — so OnFrameTick must
    // compare against this persisted value, not a same-tick before/after snapshot (which
    // would never differ, leaving the children frozen while only the scrollbar moved).
    private int _repositionedY = int.MinValue;
    private int _repositionedX = int.MinValue;

    // Set when a wheel scroll starts and consumed once on the animating→settled edge in OnFrameTick,
    // where the eased content has finished moving under a possibly-stationary cursor — the point the
    // resting hover must re-evaluate at the pointer (§M #7).
    private bool _pendingHoverRefresh;

    /// <summary>
    /// When false, overflowing content keeps the full viewport width and the
    /// vertical scrollbar paints on top of it instead of beside it. Centered
    /// content (e.g. a collapsed sidebar's icon column) would otherwise shift
    /// by half the reserved gutter whenever the list starts to overflow.
    /// </summary>
    public bool ReserveScrollbarSpace { get; set; } = true;

    /// <summary>
    /// Reserve the scrollbar lane even while content fits, so the viewport never
    /// reflows when overflow starts. Used by hosts whose content alignment must
    /// stay constant (Sidebar's icon column). Only meaningful with
    /// <see cref="ReserveScrollbarSpace"/> left true.
    /// </summary>
    public bool AlwaysReserveScrollbarSpace { get; set; }

    private readonly ScrollbarPainter _vScrollbar = new();
    private readonly ScrollbarPainter _hScrollbar = new(horizontal: true);

    /// <summary>
    /// In overlay mode the bar paints on top of full-width content, so the strip
    /// must win hit-testing over the children beneath it — otherwise the bar could
    /// never be hovered or dragged. Gutter mode keeps the strip child-free, so
    /// hits reach the viewer naturally and no claim is needed.
    /// </summary>
    internal override bool ClaimsHitTestPoint(int x, int y)
    {
        if (ReserveScrollbarSpace)
            return false;
        if (VerticalScrollEnabled && _contentHeight > Height && x >= Width - ScrollbarPainter.StripWidth)
            return true;
        return HorizontalScrollEnabled && _contentWidth > Width && y >= Height - ScrollbarPainter.StripWidth;
    }

    private const int ScrollbarInitTimerId = 203;

    // Scrollbar overlays — child HWNDs that sit on top of content
    private ScrollbarOverlay? _scrollbarOverlay; // vertical (right edge)
    private ScrollbarOverlay? _hScrollbarOverlay; // horizontal (bottom edge)

    private const int LineScrollAmount = 48; // ~3 lines at 16px each, matching WPF feel
    private const int WheelLinesPerDetent = 1;

    public bool VerticalScrollEnabled { get; set; } = true;
    public bool HorizontalScrollEnabled { get; set; }

    /// <summary>Which axes scroll — a facade over <see cref="VerticalScrollEnabled"/> and
    /// <see cref="HorizontalScrollEnabled"/>. Default <see cref="ScrollOverflow.Vertical"/>. Content is always
    /// clipped; <see cref="ScrollOverflow.Hidden"/> clips with no scrollbars.</summary>
    /// <remarks>
    /// Deliberately hides <see cref="ContainerControl.Overflow"/> (CL-5's generic Visible/Hidden clip toggle):
    /// per design-system.md §13.4, scroll-axis behaviour is this control's own job, not that enum's.
    /// </remarks>
    public new ScrollOverflow Overflow
    {
        get =>
            (VerticalScrollEnabled, HorizontalScrollEnabled) switch
            {
                (true, true) => ScrollOverflow.Both,
                (true, false) => ScrollOverflow.Vertical,
                (false, true) => ScrollOverflow.Horizontal,
                _ => ScrollOverflow.Hidden,
            };
        set
        {
            VerticalScrollEnabled = value is ScrollOverflow.Vertical or ScrollOverflow.Both;
            HorizontalScrollEnabled = value is ScrollOverflow.Horizontal or ScrollOverflow.Both;
            RequestHostLayout();
            Invalidate();
        }
    }

    // Viewport clipping is ScrollViewer's contract (§13.4) — a base-typed set of the generic
    // ContainerControl.Overflow knob must not defeat it, so the override funnel is sealed to a no-op here.
    protected override BoxStyle ApplyOverflowOverride(BoxStyle s) => s;

    public ScrollViewer()
    {
        UsesBoxModel = true;
        // Focusable starts false and is recomputed at the end of every PerformLayout — a
        // viewport only earns a tab stop once it actually has overflow to scroll (see the
        // assignment in PerformLayout). A typical Sidebar/DockPane's internal ScrollViewer
        // rarely overflows, so an unconditional true would leave a dead, ring-drawing tab
        // stop that also swallowed arrow/Home/End keys that should have bubbled.
    }

    /// <summary>
    /// Whether the viewport takes a tab stop of its own while it has overflow to scroll (default true). Turn it off
    /// when every part of the content is reached by tabbing to a control inside it, since keyboard focus scrolls its
    /// control into view; the extra stop would only ring the whole viewport.
    /// </summary>
    public bool TabStopWhenScrollable { get; set; } = true;

    /// <summary>
    /// The height of each line when the content is a column of equal lines, or 0 (the default) when it is not. While
    /// set, a vertical wheel notch scrolls the system's wheel-scroll lines (<c>SPI_GETWHEELSCROLLLINES</c>, or the
    /// lines that fit the viewport when that setting is a screen) and every wheel scroll comes to rest on a line
    /// boundary, as a native list or edit does. At 0 a notch scrolls 48 pixels.
    /// </summary>
    public int WheelLineHeight { get; set; }

    /// <summary>
    /// When true, the plain vertical wheel scrolls a viewer that only scrolls horizontally, as Shift and the wheel
    /// always do: for a strip of one line. Default false: the wheel goes on to the page around the viewer.
    /// </summary>
    public bool WheelScrollsSideways { get; set; }

    /// <summary>Test seam: stands in for the system's wheel-scroll lines. Always null in production.</summary>
    internal static Func<int>? WheelScrollLinesForTests;

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;

    // A wheel-pixel delta large enough to always clamp ScrollByPixels to an axis extent —
    // Home/End reuse the existing eased-scroll primitive instead of a separate jump path.
    private const int ExtentJump = int.MaxValue / 2;

    protected override uint GetWindowStyle()
    {
        // No WS_VSCROLL — we draw our own overlay scrollbar
        return base.GetWindowStyle() | NativeConstants.WS_CLIPCHILDREN;
    }

    // ── Box model ──

    // Transparent — inherits parent background (see GetPaintedBackground above); §6 focus ring
    // on the viewport itself (containers.md:597 — "The ScrollViewer itself takes keyboard focus
    // as one stop; §6 ring on the viewport").
    protected override BoxStyle ComputeBoxStyle() =>
        new() { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) with { Inset = _focusRingInset } : null };

    private int _focusRingInset;

    /// <summary>
    /// How far in from the viewport's bounds its focus ring is drawn, in DIPs (default 0). Content that stands in from
    /// the viewer's sides so a focused child's halo is not clipped sets this to the same reach, so the viewer's own
    /// ring lands on the content's edge rather than a few pixels outside it.
    /// </summary>
    public int FocusRingInset
    {
        get => _focusRingInset;
        set
        {
            if (_focusRingInset == value)
                return;
            _focusRingInset = value;
            InvalidateBoxStyle();
        }
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    // ── Message routing ──

    internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)
    {
        return msg switch
        {
            NativeConstants.WM_MOUSEWHEEL => HandleMouseWheel(wParam),
            NativeConstants.WM_MOUSEHWHEEL => HandleMouseHWheel(wParam),
            NativeConstants.WM_TIMER when (int)wParam == ScrollbarInitTimerId => HandleScrollbarInit(),
            _ => base.HandleMessage(msg, wParam, lParam),
        };
    }

    // ── Mouse wheel → smooth scroll ──

    private IntPtr HandleMouseWheel(IntPtr wParam)
    {
        // Shift+wheel → horizontal scroll
        int keys = LowWord(wParam);
        bool horizontal = ((keys & NativeConstants.MK_SHIFT) != 0 && HorizontalScrollEnabled) || TurnsWheelSideways;

        // Visual-node mode has no HWND, so the HWND scroll helpers (which read the client
        // rect) don't apply — route through the same path the input router uses.
        if (Handle == IntPtr.Zero)
        {
            HandleScroll(HighWord(wParam), horizontal);
            return IntPtr.Zero;
        }

        if (horizontal)
            return ScrollHorizontal(HighWord(wParam));
        if (!VerticalScrollEnabled)
            return IntPtr.Zero;
        return ScrollVertical(HighWord(wParam));
    }

    private bool TurnsWheelSideways => WheelScrollsSideways && HorizontalScrollEnabled && !VerticalScrollEnabled;

    private IntPtr HandleMouseHWheel(IntPtr wParam)
    {
        if (!HorizontalScrollEnabled || Handle == IntPtr.Zero)
            return IntPtr.Zero;
        return ScrollHorizontal(HighWord(wParam));
    }

    /// <summary>
    /// Handle scroll input from the Window's retained-mode input router.
    /// Smooth-scrolls via FrameScheduler at 120 FPS. Returns true when the scroll was consumed;
    /// false when there was nothing to scroll (e.g. vertical wheel over a non-vertical scroller
    /// or the content fits the viewport) so the router can keep walking up the tree.
    /// </summary>
    internal bool HandleScroll(int delta, bool horizontal)
    {
        horizontal |= TurnsWheelSideways;
        double scrollAmount = (double)delta / NativeConstants.WHEEL_DELTA * WheelLinesPerDetent * LineScrollAmount;

        bool moved;
        if (horizontal && HorizontalScrollEnabled)
            moved = _hScroller.ScrollByPixels((int)scrollAmount, Math.Max(0, _contentWidth - Width));
        else if (!horizontal && VerticalScrollEnabled && WheelLineHeight > 0)
        {
            int maxScroll = Math.Max(0, _contentHeight - Height);
            int lines = TakeWheelLines(delta, Height);
            if (lines == 0)
                return HasRoomToward(delta, maxScroll);
            moved = _vScroller.ScrollByLines(lines, WheelLineHeight, maxScroll);
        }
        else if (!horizontal && VerticalScrollEnabled)
            moved = _vScroller.ScrollByPixels((int)scrollAmount, Math.Max(0, _contentHeight - Height));
        else
            return false;

        if (!moved)
            return false;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        _pendingHoverRefresh = true;
        return true;
    }

    // GetClientRect reports physical pixels; layout and hit-testing run in logical units.
    private (int Width, int Height) LogicalClientSize()
    {
        NativeMethods.GetClientRect(Handle, out var rect);
        float scale = DpiUtil.ScaleFor(Handle);
        return (DpiUtil.ToLogical(rect.Width, scale), DpiUtil.ToLogical(rect.Height, scale));
    }

    private IntPtr ScrollVertical(int delta)
    {
        double scrollAmount = (double)delta / NativeConstants.WHEEL_DELTA * WheelLinesPerDetent * LineScrollAmount;
        var (_, viewH) = LogicalClientSize();
        int maxScroll = Math.Max(0, _contentHeight - viewH);
        bool moved =
            WheelLineHeight > 0
                ? _vScroller.ScrollByLines(TakeWheelLines(delta, viewH), WheelLineHeight, maxScroll)
                : _vScroller.ScrollByPixels((int)scrollAmount, maxScroll);
        if (moved)
        {
            (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
            PaintScrollbarOverlay();
            RefreshHoverAfterScroll();
        }
        return IntPtr.Zero;
    }

    private IntPtr ScrollHorizontal(int delta)
    {
        double scrollAmount = (double)delta / NativeConstants.WHEEL_DELTA * WheelLinesPerDetent * LineScrollAmount;
        var (viewW, _) = LogicalClientSize();
        if (_hScroller.ScrollByPixels((int)scrollAmount, Math.Max(0, _contentWidth - viewW)))
        {
            (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
            RefreshHoverAfterScroll();
        }
        return IntPtr.Zero;
    }

    // Wheel delta not yet worth a whole line, carried to the next event so a fine-grained wheel or touchpad (deltas
    // well under 120) still scrolls, at the same rate as a notched one.
    private double _wheelRemainder;

    // Whole lines (positive toward the top) that this delta and the carried remainder make under WheelLineHeight.
    private int TakeWheelLines(int delta, int viewportHeight)
    {
        int perNotch = WheelScrollLinesForTests?.Invoke() ?? SystemWheelScrollLines();
        if (perNotch == NativeConstants.WHEEL_PAGESCROLL)
            perNotch = Math.Max(1, viewportHeight / WheelLineHeight);
        if (perNotch <= 0)
            return 0;

        if (Math.Sign(delta) != Math.Sign(_wheelRemainder))
            _wheelRemainder = 0;
        _wheelRemainder += delta;
        int lines = (int)(_wheelRemainder * perNotch / NativeConstants.WHEEL_DELTA);
        _wheelRemainder -= (double)lines * NativeConstants.WHEEL_DELTA / perNotch;
        return lines;
    }

    private bool HasRoomToward(int delta, int maxScroll) => delta > 0 ? _vScroller.Target > 0 : _vScroller.Target < maxScroll;

    private static int SystemWheelScrollLines()
    {
        int lines = 3;
        NativeMethods.SystemParametersInfo(NativeConstants.SPI_GETWHEELSCROLLLINES, 0, ref lines, 0);
        return lines;
    }

    // HWND-mode wheel (this ScrollViewer owns an HWND, so WM_MOUSEWHEEL reaches its own HandleMessage):
    // re-evaluate hover after the content moved (§M #7). In the framework's retained (visual-node) mode
    // the ScrollViewer has no HWND, so the wheel arrives at the Window's HandleRetainedMouseWheel instead
    // and the refresh happens there — this per-control path is effectively unreached in that mode, wired
    // for correctness in case a ScrollViewer is ever hosted directly on its own HWND.
    private void RefreshHoverAfterScroll() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.RefreshHoverAtCursor();

    // ── Frame-rate independent smooth scroll (IFrameTickable) ──

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool v = _vScroller.Tick(deltaMs, Math.Max(0, _contentHeight - Height));
        bool h = _hScroller.Tick(deltaMs, Math.Max(0, _contentWidth - Width));

        // Compare to the offset last repositioned to (persisted across ticks), since the
        // time-based offset moves between ticks — a same-tick before/after compare never
        // fires, so the children would never follow the (still-moving) scrollbar.
        if (_vScroller.Offset != _repositionedY || _hScroller.Offset != _repositionedX)
        {
            RepositionChildren();
            if (!IsVisualNode)
                PaintScrollbarOverlay();
        }

        if (!v && !h)
        {
            (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.UnregisterContinuous(this);
            if (_pendingHoverRefresh)
            {
                _pendingHoverRefresh = false;
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.RefreshHoverAtCursor();
            }
        }
    }

    // ── Scrollbar overlay (HWND mode) ──

    private IntPtr HandleScrollbarInit()
    {
        NativeMethods.KillTimer(Handle, ScrollbarInitTimerId);
        PerformLayout();
        PaintScrollbarOverlay();
        return IntPtr.Zero;
    }

    private void PaintScrollbarOverlay()
    {
        var (viewW, viewH) = LogicalClientSize();

        // Vertical
        if (_scrollbarOverlay is not null && _scrollbarOverlay.Handle != IntPtr.Zero && viewH > 0 && _contentHeight > viewH)
        {
            NativeMethods.ShowWindow(_scrollbarOverlay.Handle, NativeConstants.SW_SHOWNOACTIVATE);
            NativeMethods.InvalidateRect(_scrollbarOverlay.Handle, IntPtr.Zero, true);
            NativeMethods.UpdateWindow(_scrollbarOverlay.Handle);
        }

        // Horizontal
        if (_hScrollbarOverlay is not null && _hScrollbarOverlay.Handle != IntPtr.Zero && viewW > 0 && _contentWidth > viewW)
        {
            NativeMethods.ShowWindow(_hScrollbarOverlay.Handle, NativeConstants.SW_SHOWNOACTIVATE);
            NativeMethods.InvalidateRect(_hScrollbarOverlay.Handle, IntPtr.Zero, true);
            NativeMethods.UpdateWindow(_hScrollbarOverlay.Handle);
        }
    }

    // ── Overlay scrollbar rendering ──

    private static Rectangle VScrollbarTrack(int viewW, int viewH) =>
        new(viewW - ScrollbarPainter.StripWidth, 0, ScrollbarPainter.StripWidth, viewH);

    private static Rectangle HScrollbarTrack(int viewW, int viewH) =>
        new(0, viewH - ScrollbarPainter.StripWidth, viewW, ScrollbarPainter.StripWidth);

    private void PaintScrollbar(IDrawingContext ctx, int viewW, int viewH)
    {
        if (VerticalScrollEnabled)
            _vScrollbar.Paint(ctx, VScrollbarTrack(viewW, viewH), _vScroller.Offset, _contentHeight, viewH, Tokens);
        if (HorizontalScrollEnabled)
            _hScrollbar.Paint(ctx, HScrollbarTrack(viewW, viewH), _hScroller.Offset, _contentWidth, viewW, Tokens);
        // The D2D render target presents with vsync, so this paint→invalidate loop
        // throttles to the display refresh rate while the hover fade settles.
        if (_vScrollbar.IsAnimating || _hScrollbar.IsAnimating)
            Invalidate();
    }

    // ── Visual-node scrollbar interaction ──
    // HWND mode drags via the ScrollbarOverlay child window; visual-node mode has no
    // overlay, so the ScrollViewer itself handles drags in the reserved scrollbar gutter
    // (content is laid out beside the gutter, so hit-testing routes gutter clicks here).

    /// <summary>Test/diagnostic: scroll as if the wheel turned <paramref name="notches"/> detents (negative = down).</summary>
    public void SimulateWheel(int notches) => HandleScroll(notches * NativeConstants.WHEEL_DELTA, horizontal: false);

    /// <summary>Current vertical scroll offset in pixels.</summary>
    public int ScrollY => _vScroller.Offset;

    /// <summary>Current horizontal scroll offset in pixels.</summary>
    public int ScrollX => _hScroller.Offset;

    internal bool IsScrollAnimatingForTest => _vScroller.IsAnimating || _hScroller.IsAnimating;

    internal Control CreateScrollbarOverlayForTest(bool horizontal) => new ScrollbarOverlay(this, horizontal);

    /// <summary>Total height of the scrolled content in pixels.</summary>
    public int ContentHeight => _contentHeight;

    /// <summary>Largest valid vertical scroll offset.</summary>
    public int MaxScrollY => Math.Max(0, _contentHeight - Height);

    /// <summary>Largest valid horizontal scroll offset.</summary>
    public int MaxScrollX => Math.Max(0, _contentWidth - Width);

    /// <summary>Scroll vertically by <paramref name="dy"/> pixels (positive = down), clamped to range.</summary>
    public void ScrollBy(int dy) => ScrollTo(_vScroller.Offset + dy);

    /// <summary>Scroll to an absolute vertical offset (clamped to range).</summary>
    public void ScrollTo(int y)
    {
        int n = Math.Clamp(y, 0, MaxScrollY);
        if (n == _vScroller.Offset)
            return;
        _vScroller.SnapTo(n);
        RepositionChildren();
        Invalidate();
        ScrollChanged?.Invoke();
    }

    /// <summary>
    /// Scrolls the least distance that shows all of <paramref name="descendant"/>, or its top (left) edge when it is
    /// taller (wider) than the view: vertically, and horizontally too when <see cref="HorizontalScrollEnabled"/>. Does
    /// nothing for a control that is not inside this viewer.
    /// </summary>
    public void ScrollIntoView(Control descendant)
    {
        int top = 0;
        int left = 0;
        Control? current = descendant;
        while (current is not null && current.Parent != this)
        {
            top += current.Y;
            left += current.X;
            current = current.Parent;
        }
        if (current is null)
            return;
        // The direct child sits at -offset, so adding the offset back gives the descendant's place in the content.
        top += current.Y + _vScroller.Offset;
        int bottom = top + descendant.Height;
        if (top < ScrollY)
            ScrollTo(top);
        else if (bottom > ScrollY + Height)
            ScrollTo(Math.Min(top, bottom - Height));

        if (!HorizontalScrollEnabled)
            return;
        left += current.X + _hScroller.Offset;
        int right = left + descendant.Width;
        if (left < ScrollX)
            ScrollToX(left);
        else if (right > ScrollX + Width)
            ScrollToX(Math.Min(left, right - Width));
    }

    private void ScrollToX(int x)
    {
        int n = Math.Clamp(x, 0, MaxScrollX);
        if (n == _hScroller.Offset)
            return;
        _hScroller.SnapTo(n);
        RepositionChildren();
        Invalidate();
        ScrollChanged?.Invoke();
    }

    /// <summary>Apply a painter-produced vertical drag offset, keeping the smooth-scroll
    /// lerp state in sync so the next wheel doesn't jump.</summary>
    private bool ApplyVerticalDragScroll(int offset)
    {
        bool changed = offset != _vScroller.Offset;
        _vScroller.SnapTo(offset); // also cancels any in-flight wheel ease
        if (changed)
            RepositionChildren();
        return changed;
    }

    private bool ApplyHorizontalDragScroll(int offset)
    {
        bool changed = offset != _hScroller.Offset;
        _hScroller.SnapTo(offset); // also cancels any in-flight wheel ease
        if (changed)
            RepositionChildren();
        return changed;
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (!IsVisualNode || button != MouseButton.Left)
            return;

        if (
            VerticalScrollEnabled
            && _vScrollbar.BeginDrag(VScrollbarTrack(Width, Height), x, y, _vScroller.Offset, _contentHeight, Height) is int newY
        )
        {
            ApplyVerticalDragScroll(newY);
            // Stepper clicks return an offset WITHOUT starting a drag — capturing
            // for them would leak (release only runs while IsDragging) and freeze
            // all other input until the next thumb drag.
            if (_vScrollbar.IsDragging)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            Invalidate();
            return;
        }

        if (
            HorizontalScrollEnabled
            && _hScrollbar.BeginDrag(HScrollbarTrack(Width, Height), x, y, _hScroller.Offset, _contentWidth, Width) is int newX
        )
        {
            ApplyHorizontalDragScroll(newX);
            if (_hScrollbar.IsDragging)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            Invalidate();
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (!IsVisualNode)
            return;

        if (_vScrollbar.IsDragging)
        {
            if (ApplyVerticalDragScroll(_vScrollbar.DragTo(VScrollbarTrack(Width, Height), x, y, _contentHeight, Height)))
                Invalidate();
            return;
        }

        if (_hScrollbar.IsDragging)
        {
            if (ApplyHorizontalDragScroll(_hScrollbar.DragTo(HScrollbarTrack(Width, Height), x, y, _contentWidth, Width)))
                Invalidate();
            return;
        }

        bool changed =
            VerticalScrollEnabled && _contentHeight > Height
                ? _vScrollbar.UpdateHover(VScrollbarTrack(Width, Height), x, y)
                : _vScrollbar.ClearHover();
        changed |=
            HorizontalScrollEnabled && _contentWidth > Width
                ? _hScrollbar.UpdateHover(HScrollbarTrack(Width, Height), x, y)
                : _hScrollbar.ClearHover();
        if (changed)
            Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;
        if (!_vScrollbar.IsDragging && !_hScrollbar.IsDragging)
            return;
        _vScrollbar.EndDrag();
        _hScrollbar.EndDrag();
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_vScrollbar.IsDragging || _hScrollbar.IsDragging)
            return;
        if (_vScrollbar.ClearHover() | _hScrollbar.ClearHover())
            Invalidate();
    }

    // ── Keyboard scrolling ──
    // containers.md:613 — "With viewport focus: Up/Down arrow = one line (Cell 32), PageUp/PageDown
    // = viewport height minus one line, Home/End = extents." Left/Right (one line horizontal) is
    // this task's extension for the horizontal axis, matching the vertical key map. The keyboard
    // line unit is Tokens.Cell — a separate concern from the wheel's own LineScrollAmount (48),
    // which is untouched here (CL-23 scrollbar work / Phase 8 territory).

    // A key a focused control in the content leaves unhandled bubbles here too; scrolling on it would answer a key
    // the viewport was never given and could carry that control out of view while it keeps focus.
    protected internal override bool OnKeyDown(int keyCode) =>
        (HasFocusWithinContent() ? null : ScrollByKey(keyCode)) ?? base.OnKeyDown(keyCode);

    /// <summary>
    /// Scrolls for one of the viewport's keys: null when <paramref name="keyCode"/> is no scrolling key on an enabled
    /// axis, otherwise whether the viewport moved. A control measured to its content, which leaves its paging to this
    /// viewport (<see cref="TreeView.MeasureToContent"/>), hands the key over here directly.
    /// </summary>
    internal bool? ScrollByKey(int keyCode)
    {
        int line = Tokens.Cell;

        // Each branch returns whatever ScrollByKeyboard reports, not an unconditional true —
        // a scroll key that couldn't actually move anything (already at an extent, or nothing
        // to scroll) must bubble to an ancestor that might use it instead of being swallowed.
        return keyCode switch
        {
            VkDown when VerticalScrollEnabled => ScrollByKeyboard(_vScroller, horizontal: false, -line),
            VkUp when VerticalScrollEnabled => ScrollByKeyboard(_vScroller, horizontal: false, line),
            VkPageDown when VerticalScrollEnabled => ScrollByKeyboard(_vScroller, horizontal: false, -Math.Max(0, Height - line)),
            VkPageUp when VerticalScrollEnabled => ScrollByKeyboard(_vScroller, horizontal: false, Math.Max(0, Height - line)),
            VkHome when VerticalScrollEnabled => ScrollByKeyboard(_vScroller, horizontal: false, ExtentJump),
            VkEnd when VerticalScrollEnabled => ScrollByKeyboard(_vScroller, horizontal: false, -ExtentJump),
            VkRight when HorizontalScrollEnabled => ScrollByKeyboard(_hScroller, horizontal: true, -line),
            VkLeft when HorizontalScrollEnabled => ScrollByKeyboard(_hScroller, horizontal: true, line),
            _ => null,
        };
    }

    private bool HasFocusWithinContent()
    {
        var focused = (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.FocusedControl;
        for (var ancestor = focused?.Parent; ancestor is not null; ancestor = ancestor.Parent)
            if (ReferenceEquals(ancestor, this))
                return true;
        return false;
    }

    private bool ScrollByKeyboard(SmoothScroller scroller, bool horizontal, int wheelPixels)
    {
        int maxScroll = horizontal ? MaxScrollX : MaxScrollY;
        if (!scroller.ScrollByPixels(wheelPixels, maxScroll))
            return false;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        return true;
    }

    // ── Layout ──

    /// <summary>
    /// Grow to the content's natural height instead of filling the offered one, up to whatever
    /// the offer and <see cref="Control.MaxHeight"/> allow. Off by default, because filling is the
    /// right contract for a scroller that owns a region; turn it on for one whose own height is
    /// supposed to be the answer — a dialog body that should fit short content, cap, then scroll.
    /// </summary>
    /// <remarks>
    /// Governs the HEIGHT axis only, the one a vertical scroller's owner sizes itself from.
    /// An authored <see cref="Control.Height"/> still wins; <see cref="Control.MaxHeight"/> supplies
    /// the cap through <see cref="Control.Measure"/>'s clamp, so no cap API is needed here.
    /// </remarks>
    public bool HugContent { get; set; }

    /// <summary>
    /// ScrollViewer is a fill-type control: it claims all available space.
    /// When available height is finite (inside a fixed-height Card), it fills that height.
    /// When available height is unlimited (inside another ScrollViewer), it reports content height.
    /// Under <see cref="HugContent"/> the height instead hugs the content, bounded by the offer.
    /// </summary>
    public override Size MeasureOverride(Size available)
    {
        var w =
            HasExplicitWidth ? AuthoredWidth
            : available.Width < int.MaxValue / 2 ? available.Width // finite → fill
            : _contentWidth > 0 ? _contentWidth // measured content
            : 0;
        var h =
            HasExplicitHeight ? AuthoredHeight
            : HugContent ? HugHeight(w, available.Height)
            : available.Height < int.MaxValue / 2 ? available.Height // finite → fill
            : _contentHeight > 0 ? _contentHeight // measured content
            : 0;
        return new Size(w, h);
    }

    // The same child measure PerformLayout runs, but during measure — _contentHeight is only
    // filled in by PerformLayout, which is far too late for an owner sizing itself from this.
    private int HugHeight(int width, int availableHeight)
    {
        int measureW = HorizontalScrollEnabled ? int.MaxValue : width;
        int natural = 0;
        foreach (var child in Children)
            if (child.Visible)
                natural += child.Measure(new Size(measureW, int.MaxValue)).Height;
        return availableHeight < int.MaxValue / 2 ? Math.Min(natural, availableHeight) : natural;
    }

    /// <summary>
    /// Per-child measured heights captured during <see cref="PerformLayout"/>.
    /// Re-used by <see cref="ArrangeChildren"/> so a theme change that
    /// grows or shrinks children flows through to the scrollable content area,
    /// instead of reusing the prior arranged child heights cached as
    /// <c>child.Height</c>.
    /// </summary>
    private int[] _measuredHeights = [];

    public override void PerformLayout()
    {
        int viewW,
            viewH;

        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0 || Children.Count == 0)
                return;
            viewW = Width;
            viewH = Height;
        }
        else
        {
            if (Handle == IntPtr.Zero || Children.Count == 0)
                return;
            (viewW, viewH) = LogicalClientSize();
        }

        // Resolve ONCE, against viewport width, before BOTH measure passes below. The two passes
        // differ by the scrollbar strip, so resolving per pass would flip any breakpoint falling
        // inside that window — hide, content fits, no bar, full width, show, overflow, bar.
        // The query subject is the viewport, never the content extent.
        ResolveResponsive(viewW - Padding.Horizontal, widthIsImposed: true);

        // First pass: measure at full width to determine if scrollbar is needed.
        _contentWidth = 0;
        _contentHeight = 0;
        if (_measuredHeights.Length < Children.Count)
            _measuredHeights = new int[Children.Count];

        int measureW = HorizontalScrollEnabled ? int.MaxValue : viewW;

        for (int i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (!child.Visible)
            {
                _measuredHeights[i] = 0;
                continue;
            }
            var desired = child.Measure(new Size(measureW, int.MaxValue));
            _measuredHeights[i] = desired.Height;
            _contentWidth = Math.Max(_contentWidth, desired.Width);
            _contentHeight += desired.Height;
        }

        // Re-measure at narrower width when a vertical scrollbar will eat viewport
        // real estate, so content reserves space for the scrollbar instead of
        // rendering underneath it (WPF/Win32 non-overlay behaviour) — both the
        // HWND overlay and the visual-node inline scrollbar.
        if (
            VerticalScrollEnabled
            && ReserveScrollbarSpace
            && (AlwaysReserveScrollbarSpace || _contentHeight > viewH)
            && !HorizontalScrollEnabled
        )
        {
            int scrollbarReserve = ScrollbarPainter.StripWidth;
            _contentWidth = 0;
            _contentHeight = 0;
            for (int i = 0; i < Children.Count; i++)
            {
                var child = Children[i];
                if (!child.Visible)
                {
                    _measuredHeights[i] = 0;
                    continue;
                }
                var desired = child.Measure(new Size(viewW - scrollbarReserve, int.MaxValue));
                _measuredHeights[i] = desired.Height;
                _contentWidth = Math.Max(_contentWidth, desired.Width);
                _contentHeight += desired.Height;
            }
        }

        // Clamp the scroll offset to the new content size — a theme change
        // that shrinks the content shorter than the current scrollY would
        // otherwise leave the viewport scrolled past the end.
        int maxScroll = Math.Max(0, _contentHeight - viewH);
        _vScroller.ClampTo(maxScroll);
        _hScroller.ClampTo(Math.Max(0, _contentWidth - viewW));

        // Re-derive on every layout pass (not just construction) so growing/shrinking
        // content after the fact — e.g. a Sidebar section expanding — flips the tab stop
        // on or off instead of freezing whatever was true when the control was built.
        Focusable =
            TabStopWhenScrollable
            && ((VerticalScrollEnabled && _contentHeight > viewH) || (HorizontalScrollEnabled && _contentWidth > viewW));

        ArrangeChildren(viewW, viewH);

        if (!IsVisualNode)
        {
            PositionScrollbarOverlay();
            PaintScrollbarOverlay();
        }
    }

    private void RepositionChildren()
    {
        // Record what we're repositioning to so OnFrameTick's cross-tick gate stays accurate
        // (every reposition path — wheel, drag, ScrollTo, layout — flows through here).
        _repositionedY = _vScroller.Offset;
        _repositionedX = _hScroller.Offset;

        if (Children.Count == 0)
            return;

        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return;

            // Fast path: only update Y positions without triggering full layout/measure.
            // Scroll changes offset, not sizes — no re-measurement needed.
            int yPos = -_vScroller.Offset;
            int xPos = -_hScroller.Offset;
            foreach (var child in Children)
            {
                if (!child.Visible)
                    continue;
                child.SetPositionOnly(xPos, yPos);
                yPos += child.Height;
            }
        }
        else
        {
            if (Handle == IntPtr.Zero)
                return;
            var (viewW, viewH) = LogicalClientSize();
            ArrangeChildren(viewW, viewH);
        }

        ScrollChanged?.Invoke();
    }

    private void ArrangeChildren(int viewW, int viewH)
    {
        // Reserve space for the vertical scrollbar when content overflows so content
        // is laid out beside it, not underneath (both HWND overlay and visual-node inline).
        int scrollbarReserve =
            (VerticalScrollEnabled && ReserveScrollbarSpace && (AlwaysReserveScrollbarSpace || _contentHeight > viewH))
                ? ScrollbarPainter.StripWidth
                : 0;
        int contentW = HorizontalScrollEnabled ? Math.Max(viewW - scrollbarReserve, _contentWidth) : viewW - scrollbarReserve;

        int yPos = -_vScroller.Offset;
        int xPos = -_hScroller.Offset;
        for (int i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (!child.Visible)
                continue;
            // Use the freshly measured height from PerformLayout's measure pass;
            // falling back to the cached arranged height would freeze the
            // viewport at the old content size after a theme change.
            int childH =
                i < _measuredHeights.Length && _measuredHeights[i] > 0 ? _measuredHeights[i]
                : child.Height > 0 ? child.Height
                : _contentHeight;
            child.ArrangeOverride(new Rectangle(xPos, yPos, contentW, childH));
            yPos += childH;
        }
    }

    // ── Painting ──

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();

        // Create scrollbar overlays AFTER content children (base.OnHandleCreated creates them)
        if (VerticalScrollEnabled)
        {
            _scrollbarOverlay = new ScrollbarOverlay(this, isHorizontal: false);
            _scrollbarOverlay.CreateHandle(Handle);
        }
        if (HorizontalScrollEnabled)
        {
            _hScrollbarOverlay = new ScrollbarOverlay(this, isHorizontal: true);
            _hScrollbarOverlay.CreateHandle(Handle);
        }

        // Now PerformLayout knows about the overlay and can reserve space + position it
        PerformLayout();

        // Deferred init: re-layout and paint scrollbar after the window is fully sized
        NativeMethods.SetTimer(Handle, ScrollbarInitTimerId, 50, IntPtr.Zero);
    }

    private void PositionScrollbarOverlay()
    {
        NativeMethods.GetClientRect(Handle, out var rect); // physical pixels
        // StripWidth is a logical layout constant, but every SetWindowPos below is physical.
        var overlaySize = DpiUtil.ToPhysical(ScrollbarPainter.StripWidth, DpiUtil.ScaleFor(Handle));

        // Vertical scrollbar — right edge
        if (_scrollbarOverlay is not null && _scrollbarOverlay.Handle != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _scrollbarOverlay.Handle,
                IntPtr.Zero,
                rect.Width - overlaySize,
                0,
                overlaySize,
                rect.Height,
                0x0040 | Window.DrivenNoActivate
            ); // SWP_SHOWWINDOW
        }

        // Horizontal scrollbar — bottom edge
        if (_hScrollbarOverlay is not null && _hScrollbarOverlay.Handle != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hScrollbarOverlay.Handle,
                IntPtr.Zero,
                0,
                rect.Height - overlaySize,
                rect.Width,
                overlaySize,
                0x0040 | Window.DrivenNoActivate
            ); // SWP_SHOWWINDOW
        }
    }

    protected internal override void OnResize()
    {
        base.OnResize(); // calls PerformLayout → measures content + arranges children
        PositionScrollbarOverlay();
        PaintScrollbarOverlay();
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // In visual-node mode, paint scrollbar AFTER children so it sits on
        // top of any control whose hover/active background spans the full
        // viewport width. Foreground hook is called outside the ClipChildren
        // clip so the thumb paints over everything in the row.
        if (IsVisualNode)
            PaintScrollbar(ctx, contentArea.Width, contentArea.Height);
    }

    // ── Helpers ──

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));

    /// <summary>
    /// A thin child HWND overlay that paints only the scrollbar thumb.
    /// Created last so it's on top of content children in Z-order.
    /// </summary>
    private sealed class ScrollbarOverlay : Control
    {
        private readonly ScrollViewer _owner;
        private readonly bool _horizontal;

        public ScrollbarOverlay(ScrollViewer owner, bool isHorizontal)
        {
            _owner = owner;
            _horizontal = isHorizontal;
            Cursor = CursorType.Arrow;
            Parent = owner;
        }

        protected override string GetWindowClassName() => _horizontal ? "DarkraiseHScrollOverlay" : "DarkraiseVScrollOverlay";

        /// <summary>The strip is transparent — pre-filling the global Background would
        /// paint a visible band over content laid out beside/beneath the overlay.</summary>
        public override Color GetPaintedBackground() => GetInheritedBackground();

        private ScrollbarPainter Painter => _horizontal ? _owner._hScrollbar : _owner._vScrollbar;
        private Rectangle Track => new(0, 0, Width, Height);
        private int ContentSize => _horizontal ? _owner._contentWidth : _owner._contentHeight;
        private int ViewSize => _horizontal ? Width : Height;
        private int ScrollPos => _horizontal ? _owner._hScroller.Offset : _owner._vScroller.Offset;

        private void ApplyDragScroll(int offset)
        {
            if (_horizontal)
            {
                if (!_owner.ApplyHorizontalDragScroll(offset))
                    return;
            }
            else
            {
                if (!_owner.ApplyVerticalDragScroll(offset))
                    return;
            }
            Invalidate();
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
        {
            Painter.Paint(ctx, Track, ScrollPos, ContentSize, ViewSize, Tokens);
            if (Painter.IsAnimating)
                Invalidate();
        }

        protected internal override void OnMouseEnter()
        {
            base.OnMouseEnter();
            if (Painter.SyncState(hovered: true, Painter.IsDragging))
                Invalidate();
        }

        protected internal override void OnMouseLeave()
        {
            base.OnMouseLeave();
            if (Painter.SyncState(hovered: false, Painter.IsDragging))
                Invalidate();
        }

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            if (button != MouseButton.Left)
                return;
            if (Painter.BeginDrag(Track, x, y, ScrollPos, ContentSize, ViewSize) is not int newOffset)
                return;

            ApplyDragScroll(newOffset);
            // Stepper clicks don't start a drag — capturing for them would leak
            // (mouse-up releases only while Painter.IsDragging).
            if (Painter.IsDragging)
                NativeMethods.SetCapture(Handle);
        }

        protected internal override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            if (button != MouseButton.Left)
                return;
            if (!Painter.IsDragging)
                return;
            Painter.EndDrag();
            NativeMethods.ReleaseCapture();
            Invalidate();
        }

        internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == NativeConstants.WM_MOUSEMOVE && Painter.IsDragging)
            {
                int mx = (short)(lParam.ToInt64() & 0xFFFF);
                int my = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                ApplyDragScroll(Painter.DragTo(Track, mx, my, ContentSize, ViewSize));
                return IntPtr.Zero;
            }

            if (msg == NativeConstants.WM_MOUSEWHEEL || msg == NativeConstants.WM_MOUSEHWHEEL)
                return _owner.HandleMessage(msg, wParam, lParam);

            return base.HandleMessage(msg, wParam, lParam);
        }
    }
}
