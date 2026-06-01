namespace Darkraise.Win32UI.Controls;

using System.Runtime.InteropServices;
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

    internal event Action? ScrollChanged;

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

    // Overlay scrollbar — configurable
    public int ScrollbarWidth { get; set; } = 8;
    public int ScrollbarMargin { get; set; } = 3;
    public int ScrollbarMinThumbHeight { get; set; } = 24;
    private bool _scrollbarHovered;
    private bool _scrollbarDragging;
    private int _dragStartY;
    private int _dragStartScrollY;

    // Scrollbar visibility
    private bool _scrollbarVisible = true; // always visible when content overflows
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
            NativeConstants.WM_LBUTTONDOWN => base.HandleMessage(msg, wParam, lParam),
            NativeConstants.WM_LBUTTONUP => base.HandleMessage(msg, wParam, lParam),
            NativeConstants.WM_MOUSEMOVE => base.HandleMessage(msg, wParam, lParam),
            _ => base.HandleMessage(msg, wParam, lParam),
        };
    }

    // ── Mouse wheel → smooth scroll ──

    private IntPtr HandleMouseWheel(IntPtr wParam)
    {
        if (Handle == IntPtr.Zero)
            return IntPtr.Zero;

        // Shift+wheel → horizontal scroll
        int keys = LowWord(wParam);
        if ((keys & NativeConstants.MK_SHIFT) != 0 && HorizontalScrollEnabled)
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

        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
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

        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
        ShowScrollbar();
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

        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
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
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    // ── Scrollbar drag ──

    private IntPtr HandleScrollbarMouseDown(IntPtr lParam)
    {
        int x = (short)(lParam.ToInt64() & 0xFFFF);
        int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int scrollbarX = clientRect.Width - ScrollbarWidth - ScrollbarMargin;

        if (x >= scrollbarX && _contentHeight > clientRect.Height)
        {
            _scrollbarDragging = true;
            _dragStartY = y;
            _dragStartScrollY = _scrollY;
            NativeMethods.SetCapture(Handle);
            return IntPtr.Zero;
        }

        return base.HandleMessage(NativeConstants.WM_LBUTTONDOWN, IntPtr.Zero, lParam);
    }

    private IntPtr HandleScrollbarMouseUp(IntPtr lParam)
    {
        if (_scrollbarDragging)
        {
            _scrollbarDragging = false;
            NativeMethods.ReleaseCapture();
            return IntPtr.Zero;
        }
        return base.HandleMessage(NativeConstants.WM_LBUTTONUP, IntPtr.Zero, lParam);
    }

    private IntPtr HandleScrollbarMouseMove(IntPtr lParam)
    {
        if (_scrollbarDragging)
        {
            int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            NativeMethods.GetClientRect(Handle, out var clientRect);
            int trackHeight = clientRect.Height;
            int maxScroll = Math.Max(0, _contentHeight - clientRect.Height);

            if (trackHeight > 0 && maxScroll > 0)
            {
                int deltaY = y - _dragStartY;
                double scrollRatio = (double)maxScroll / (trackHeight - GetThumbHeight(trackHeight));
                int newScroll = (int)(_dragStartScrollY + deltaY * scrollRatio);
                _scrollY = Math.Clamp(newScroll, 0, maxScroll);
                _currentScrollY = _scrollY;
                _targetScrollY = _scrollY;
                RepositionChildren();
                PaintScrollbarOverlay();
            }
            return IntPtr.Zero;
        }

        // Check hover on scrollbar area
        int mx = (short)(lParam.ToInt64() & 0xFFFF);
        NativeMethods.GetClientRect(Handle, out var cr);
        bool wasHovered = _scrollbarHovered;
        _scrollbarHovered = mx >= cr.Width - ScrollbarWidth - ScrollbarMargin * 2;
        if (wasHovered != _scrollbarHovered)
            ShowScrollbar();

        return base.HandleMessage(NativeConstants.WM_MOUSEMOVE, IntPtr.Zero, lParam);
    }

    // ── Scrollbar visibility (fade in/out) ──

    private void ShowScrollbar()
    {
        PaintScrollbarOverlay();
    }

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

    private int GetThumbHeight(int trackHeight)
    {
        if (_contentHeight <= 0)
            return 0;
        int thumbH = (int)((double)trackHeight * trackHeight / _contentHeight);
        return Math.Max(thumbH, ScrollbarMinThumbHeight);
    }

    private void PaintScrollbar(IDrawingContext ctx, int viewW, int viewH)
    {
        if (!VerticalScrollEnabled || _contentHeight <= viewH)
            return;
        if (!_scrollbarVisible && !_scrollbarHovered && !_scrollbarDragging)
            return;

        int maxScroll = _contentHeight - viewH;
        int thumbH = GetThumbHeight(viewH);
        int trackSpace = viewH - thumbH;
        int thumbY = maxScroll > 0 ? (int)((double)_scrollY / maxScroll * trackSpace) : 0;

        int scrollbarX = viewW - ScrollbarWidth - ScrollbarMargin;

        // Thumb color: subtle when idle, brighter when hovered/dragging
        var thumbColor =
            _scrollbarDragging ? Tokens.ForegroundMuted
            : _scrollbarHovered ? Tokens.ForegroundSubtle
            : new Color(Tokens.ForegroundMuted.R, Tokens.ForegroundMuted.G, Tokens.ForegroundMuted.B, 160);

        ctx.FillRoundedRect(scrollbarX, thumbY, ScrollbarWidth, thumbH, ScrollbarWidth / 2, thumbColor);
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

        // Re-measure at narrower width when a vertical scrollbar will eat
        // viewport real estate. HWND-mode overlay only — visual-node mode
        // paints the scrollbar inline without reserving extra width.
        bool hasScrollbarOverlay = !IsVisualNode && _scrollbarOverlay is not null;
        if (_contentHeight > viewH && hasScrollbarOverlay && !HorizontalScrollEnabled)
        {
            int scrollbarReserve = ScrollbarWidth + ScrollbarMargin * 2;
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
        // Reserve space for vertical scrollbar when content overflows
        // In visual-node mode, no HWND overlay — paint scrollbar inline instead
        bool hasScrollbarOverlay = !IsVisualNode && _scrollbarOverlay is not null;
        int scrollbarReserve = (_contentHeight > viewH && hasScrollbarOverlay) ? ScrollbarWidth + ScrollbarMargin * 2 : 0;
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
        var overlaySize = ScrollbarWidth + ScrollbarMargin * 2;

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
        private bool _dragging;
        private int _dragStart;
        private int _dragStartScroll;

        public ScrollbarOverlay(ScrollViewer owner, bool isHorizontal)
        {
            _owner = owner;
            _horizontal = isHorizontal;
            Cursor = CursorType.Arrow;
            Parent = owner;
        }

        protected override string GetWindowClassName() => _horizontal ? "DarkraiseHScrollOverlay" : "DarkraiseVScrollOverlay";

        private int ContentSize => _horizontal ? _owner._contentWidth : _owner._contentHeight;
        private int ViewSize => _horizontal ? Width : Height;
        private int ScrollPos => _horizontal ? _owner._scrollX : _owner._scrollY;

        private int GetThumbSize(int trackSize)
        {
            if (ContentSize <= 0)
                return 0;
            int thumb = (int)((double)trackSize * trackSize / ContentSize);
            return Math.Max(thumb, _owner.ScrollbarMinThumbHeight);
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
        {
            var track = ViewSize;
            var content = ContentSize;
            if (content <= track)
                return;

            int maxScroll = content - track;
            int thumbSize = GetThumbSize(track);
            int trackSpace = track - thumbSize;
            int thumbPos = maxScroll > 0 ? (int)((double)ScrollPos / maxScroll * trackSpace) : 0;

            var thumbColor =
                _dragging ? Tokens.ForegroundMuted
                : IsHovered ? Tokens.ForegroundSubtle
                : new Color(Tokens.ForegroundMuted.R, Tokens.ForegroundMuted.G, Tokens.ForegroundMuted.B, 160);

            var sbw = _owner.ScrollbarWidth;
            var sbm = _owner.ScrollbarMargin;
            var radius = sbw / 2;

            if (_horizontal)
                ctx.FillRoundedRect(thumbPos, sbm, thumbSize, sbw, radius, thumbColor);
            else
                ctx.FillRoundedRect(sbm, thumbPos, sbw, thumbSize, radius, thumbColor);
        }

        protected internal override void OnMouseEnter()
        {
            base.OnMouseEnter();
            _owner._scrollbarHovered = true;
            Invalidate();
        }

        protected internal override void OnMouseLeave()
        {
            base.OnMouseLeave();
            _owner._scrollbarHovered = false;
            Invalidate();
        }

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            if (button != MouseButton.Left)
                return;

            _dragging = true;
            _owner._scrollbarDragging = true;
            _dragStart = _horizontal ? x : y;
            _dragStartScroll = _horizontal ? _owner._scrollX : _owner._scrollY;
            NativeMethods.SetCapture(Handle);
            Invalidate();
        }

        protected internal override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            if (_dragging)
            {
                _dragging = false;
                _owner._scrollbarDragging = false;
                NativeMethods.ReleaseCapture();
                Invalidate();
            }
        }

        internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == NativeConstants.WM_MOUSEMOVE && _dragging)
            {
                int pos = _horizontal ? (short)(lParam.ToInt64() & 0xFFFF) : (short)((lParam.ToInt64() >> 16) & 0xFFFF);

                var track = ViewSize;
                int maxScroll = Math.Max(0, ContentSize - track);

                if (track > 0 && maxScroll > 0)
                {
                    int thumbSize = GetThumbSize(track);
                    int trackSpace = track - thumbSize;
                    if (trackSpace > 0)
                    {
                        int delta = pos - _dragStart;
                        double scrollRatio = (double)maxScroll / trackSpace;
                        int newScroll = Math.Clamp((int)(_dragStartScroll + delta * scrollRatio), 0, maxScroll);

                        if (_horizontal)
                        {
                            _owner._scrollX = newScroll;
                            _owner._currentScrollX = newScroll;
                            _owner._targetScrollX = newScroll;
                        }
                        else
                        {
                            _owner._scrollY = newScroll;
                            _owner._currentScrollY = newScroll;
                            _owner._targetScrollY = newScroll;
                        }
                        _owner.RepositionChildren();
                        Invalidate();
                    }
                }
                return IntPtr.Zero;
            }

            if (msg == NativeConstants.WM_MOUSEWHEEL || msg == NativeConstants.WM_MOUSEHWHEEL)
                return _owner.HandleMessage(msg, wParam, lParam);

            return base.HandleMessage(msg, wParam, lParam);
        }
    }
}
