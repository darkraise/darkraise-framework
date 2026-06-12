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

    private int _scrollY;
    private int _scrollX;
    private int _contentHeight;
    private int _contentWidth;

    // Smooth scroll animation — vertical
    private double _targetScrollY;
    private double _currentScrollY;
    private bool _animatingV;

    // Smooth scroll animation — horizontal
    private double _targetScrollX;
    private double _currentScrollX;
    private bool _animatingH;

    private const double ScrollLerp = 0.35;
    private const double ScrollLerpRefMs = 16.0;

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

    public ScrollViewer()
    {
        UsesBoxModel = true;
    }

    protected override uint GetWindowStyle()
    {
        // No WS_VSCROLL — we draw our own overlay scrollbar
        return base.GetWindowStyle() | NativeConstants.WS_CLIPCHILDREN;
    }

    // ── Box model ──

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default; // transparent — inherits parent background

    // ── Message routing ──

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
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
        bool horizontal = (keys & NativeConstants.MK_SHIFT) != 0 && HorizontalScrollEnabled;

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
        double scrollAmount = (double)delta / NativeConstants.WHEEL_DELTA * WheelLinesPerDetent * LineScrollAmount;

        if (horizontal && HorizontalScrollEnabled)
        {
            int maxScroll = Math.Max(0, _contentWidth - Width);
            if (maxScroll <= 0)
                return false;

            bool scrollingLeft = scrollAmount > 0;
            bool animatingRight = _targetScrollX > _currentScrollX + 1;
            if (_animatingH && scrollingLeft == animatingRight)
                _targetScrollX = _currentScrollX;

            double newTarget = Math.Clamp(_targetScrollX - scrollAmount, 0, maxScroll);
            if (Math.Abs(newTarget - _targetScrollX) < 0.5)
                return false;
            _targetScrollX = newTarget;

            if (!_animatingH)
            {
                _currentScrollX = _scrollX;
                _animatingH = true;
            }
        }
        else if (!horizontal && VerticalScrollEnabled)
        {
            int maxScroll = Math.Max(0, _contentHeight - Height);
            if (maxScroll <= 0)
                return false;

            bool scrollingUp = scrollAmount > 0;
            bool animatingDown = _targetScrollY > _currentScrollY + 1;
            if (_animatingV && scrollingUp == animatingDown)
                _targetScrollY = _currentScrollY;

            double newTarget = Math.Clamp(_targetScrollY - scrollAmount, 0, maxScroll);
            if (Math.Abs(newTarget - _targetScrollY) < 0.5)
                return false;
            _targetScrollY = newTarget;

            if (!_animatingV)
            {
                _currentScrollY = _scrollY;
                _animatingV = true;
            }
        }
        else
        {
            return false;
        }

        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        return true;
    }

    private IntPtr ScrollVertical(int delta)
    {
        double scrollAmount = (double)delta / NativeConstants.WHEEL_DELTA * WheelLinesPerDetent * LineScrollAmount;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int maxScroll = Math.Max(0, _contentHeight - clientRect.Height);

        bool scrollingUp = scrollAmount > 0;
        bool animatingDown = _targetScrollY > _currentScrollY + 1;
        if (_animatingV && scrollingUp == animatingDown)
            _targetScrollY = _currentScrollY;

        _targetScrollY = Math.Clamp(_targetScrollY - scrollAmount, 0, maxScroll);

        if (!_animatingV)
        {
            _currentScrollY = _scrollY;
            _animatingV = true;
        }

        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        PaintScrollbarOverlay();
        return IntPtr.Zero;
    }

    private IntPtr ScrollHorizontal(int delta)
    {
        double scrollAmount = (double)delta / NativeConstants.WHEEL_DELTA * WheelLinesPerDetent * LineScrollAmount;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int maxScroll = Math.Max(0, _contentWidth - clientRect.Width);

        bool scrollingLeft = scrollAmount > 0;
        bool animatingRight = _targetScrollX > _currentScrollX + 1;
        if (_animatingH && scrollingLeft == animatingRight)
            _targetScrollX = _currentScrollX;

        _targetScrollX = Math.Clamp(_targetScrollX - scrollAmount, 0, maxScroll);

        if (!_animatingH)
        {
            _currentScrollX = _scrollX;
            _animatingH = true;
        }

        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        return IntPtr.Zero;
    }

    // ── Frame-rate independent smooth scroll (IFrameTickable) ──

    public void OnFrameTick(float deltaMs)
    {
        double factor = 1.0 - Math.Pow(1.0 - ScrollLerp, deltaMs / ScrollLerpRefMs);
        bool changed = false;

        if (_animatingV)
        {
            _currentScrollY += (_targetScrollY - _currentScrollY) * factor;
            if (Math.Abs(_targetScrollY - _currentScrollY) < 1.5)
            {
                _currentScrollY = _targetScrollY;
                _animatingV = false;
            }
            int newY = (int)Math.Round(_currentScrollY);
            if (newY != _scrollY)
            {
                _scrollY = newY;
                changed = true;
            }
        }

        if (_animatingH)
        {
            _currentScrollX += (_targetScrollX - _currentScrollX) * factor;
            if (Math.Abs(_targetScrollX - _currentScrollX) < 1.5)
            {
                _currentScrollX = _targetScrollX;
                _animatingH = false;
            }
            int newX = (int)Math.Round(_currentScrollX);
            if (newX != _scrollX)
            {
                _scrollX = newX;
                changed = true;
            }
        }

        if (changed)
        {
            RepositionChildren();
            if (!IsVisualNode)
                PaintScrollbarOverlay();
        }

        if (!_animatingV && !_animatingH)
            (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.UnregisterContinuous(this);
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
        NativeMethods.GetClientRect(Handle, out var cr);

        // Vertical
        if (
            _scrollbarOverlay is not null
            && _scrollbarOverlay.Handle != IntPtr.Zero
            && cr.Height > 0
            && _contentHeight > cr.Height
        )
        {
            NativeMethods.ShowWindow(_scrollbarOverlay.Handle, NativeConstants.SW_SHOWNOACTIVATE);
            NativeMethods.InvalidateRect(_scrollbarOverlay.Handle, IntPtr.Zero, true);
            NativeMethods.UpdateWindow(_scrollbarOverlay.Handle);
        }

        // Horizontal
        if (
            _hScrollbarOverlay is not null
            && _hScrollbarOverlay.Handle != IntPtr.Zero
            && cr.Width > 0
            && _contentWidth > cr.Width
        )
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
            _vScrollbar.Paint(ctx, VScrollbarTrack(viewW, viewH), _scrollY, _contentHeight, viewH, Tokens);
        if (HorizontalScrollEnabled)
            _hScrollbar.Paint(ctx, HScrollbarTrack(viewW, viewH), _scrollX, _contentWidth, viewW, Tokens);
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
    public int ScrollY => _scrollY;

    /// <summary>Total height of the scrolled content in pixels.</summary>
    public int ContentHeight => _contentHeight;

    /// <summary>Largest valid vertical scroll offset.</summary>
    public int MaxScrollY => Math.Max(0, _contentHeight - Height);

    /// <summary>Scroll vertically by <paramref name="dy"/> pixels (positive = down), clamped to range.</summary>
    public void ScrollBy(int dy) => ScrollTo(_scrollY + dy);

    /// <summary>Scroll to an absolute vertical offset (clamped to range).</summary>
    public void ScrollTo(int y)
    {
        int n = Math.Clamp(y, 0, MaxScrollY);
        if (n == _scrollY)
            return;
        _scrollY = n;
        _currentScrollY = n;
        _targetScrollY = n;
        _animatingV = false;
        RepositionChildren();
        Invalidate();
        ScrollChanged?.Invoke();
    }

    /// <summary>Apply a painter-produced vertical drag offset, keeping the smooth-scroll
    /// lerp state (_currentScrollY/_targetScrollY) in sync so the next wheel doesn't jump.</summary>
    private bool ApplyVerticalDragScroll(int offset)
    {
        _currentScrollY = offset;
        _targetScrollY = offset;
        _animatingV = false;
        if (offset == _scrollY)
            return false;
        _scrollY = offset;
        RepositionChildren();
        return true;
    }

    private bool ApplyHorizontalDragScroll(int offset)
    {
        _currentScrollX = offset;
        _targetScrollX = offset;
        _animatingH = false;
        if (offset == _scrollX)
            return false;
        _scrollX = offset;
        RepositionChildren();
        return true;
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (!IsVisualNode || button != MouseButton.Left)
            return;

        if (
            VerticalScrollEnabled
            && _vScrollbar.BeginDrag(VScrollbarTrack(Width, Height), x, y, _scrollY, _contentHeight, Height) is int newY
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
            && _hScrollbar.BeginDrag(HScrollbarTrack(Width, Height), x, y, _scrollX, _contentWidth, Width) is int newX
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

    // ── Layout ──

    /// <summary>
    /// ScrollViewer is a fill-type control: it claims all available space.
    /// When available height is finite (inside a fixed-height Card), it fills that height.
    /// When available height is unlimited (inside another ScrollViewer), it reports content height.
    /// </summary>
    public override Size MeasureOverride(Size available)
    {
        var w = HasExplicitWidth ? Width : available.Width;
        var h =
            HasExplicitHeight ? Height
            : available.Height < int.MaxValue / 2 ? available.Height // finite → fill
            : _contentHeight > 0 ? _contentHeight // measured content
            : 0;
        return new Size(w, h);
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
            NativeMethods.GetClientRect(Handle, out var clientRect);
            viewW = clientRect.Width;
            viewH = clientRect.Height;
        }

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
            var desired = child.MeasureOverride(new Size(measureW, int.MaxValue));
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
                var desired = child.MeasureOverride(new Size(viewW - scrollbarReserve, int.MaxValue));
                _measuredHeights[i] = desired.Height;
                _contentWidth = Math.Max(_contentWidth, desired.Width);
                _contentHeight += desired.Height;
            }
        }

        // Clamp the scroll offset to the new content size — a theme change
        // that shrinks the content shorter than the current scrollY would
        // otherwise leave the viewport scrolled past the end.
        int maxScroll = Math.Max(0, _contentHeight - viewH);
        if (_scrollY > maxScroll)
        {
            _scrollY = maxScroll;
            _currentScrollY = maxScroll;
            _targetScrollY = maxScroll;
        }
        int maxScrollX = Math.Max(0, _contentWidth - viewW);
        if (_scrollX > maxScrollX)
        {
            _scrollX = maxScrollX;
            _currentScrollX = maxScrollX;
            _targetScrollX = maxScrollX;
        }

        ArrangeChildren(viewW, viewH);

        if (!IsVisualNode)
        {
            PositionScrollbarOverlay();
            PaintScrollbarOverlay();
        }
    }

    private void RepositionChildren()
    {
        if (Children.Count == 0)
            return;

        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return;

            // Fast path: only update Y positions without triggering full layout/measure.
            // Scroll changes offset, not sizes — no re-measurement needed.
            int yPos = -_scrollY;
            int xPos = -_scrollX;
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
            NativeMethods.GetClientRect(Handle, out var clientRect);
            ArrangeChildren(clientRect.Width, clientRect.Height);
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

        int yPos = -_scrollY;
        int xPos = -_scrollX;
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
        NativeMethods.GetClientRect(Handle, out var rect);
        var overlaySize = ScrollbarPainter.StripWidth;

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
                0x0040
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
                0x0040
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
        private int ScrollPos => _horizontal ? _owner._scrollX : _owner._scrollY;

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
