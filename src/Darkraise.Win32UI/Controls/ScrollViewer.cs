namespace Darkraise.Win32UI.Controls;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A container that clips its content to the visible area and scrolls via native Win32
/// scrollbars (WS_VSCROLL / WS_HSCROLL) and the mouse wheel.
/// </summary>
public class ScrollViewer : ContainerControl
{
    // Current scroll offset (pixels already scrolled, positive = scrolled down/right)
    private int _scrollY;
    private int _scrollX;

    // Measured size of all children combined
    private int _contentHeight;
    private int _contentWidth;

    // Scroll step constants
    private const int LineScrollAmount = 20;
    private const int WheelLinesPerDetent = 3;

    public bool VerticalScrollEnabled { get; set; } = true;
    public bool HorizontalScrollEnabled { get; set; }

    // ── Window style ──────────────────────────────────────────────────────────

    protected override uint GetWindowStyle()
    {
        var style = base.GetWindowStyle();
        if (VerticalScrollEnabled) style |= NativeConstants.WS_VSCROLL;
        if (HorizontalScrollEnabled) style |= NativeConstants.WS_HSCROLL;
        return style;
    }

    // ── Message routing ───────────────────────────────────────────────────────

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        return msg switch
        {
            NativeConstants.WM_VSCROLL    => HandleVScroll(wParam),
            NativeConstants.WM_HSCROLL    => HandleHScroll(wParam),
            NativeConstants.WM_MOUSEWHEEL => HandleMouseWheel(wParam),
            _                             => base.HandleMessage(msg, wParam, lParam),
        };
    }

    // ── Scroll message handlers ───────────────────────────────────────────────

    private IntPtr HandleVScroll(IntPtr wParam)
    {
        if (!VerticalScrollEnabled || Handle == IntPtr.Zero) return IntPtr.Zero;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int pageHeight = clientRect.Height;
        int maxScroll = Math.Max(0, _contentHeight - pageHeight);

        int request = LowWord(wParam);
        int newY = request switch
        {
            NativeConstants.SB_LINEUP        => _scrollY - LineScrollAmount,
            NativeConstants.SB_LINEDOWN      => _scrollY + LineScrollAmount,
            NativeConstants.SB_PAGEUP        => _scrollY - pageHeight,
            NativeConstants.SB_PAGEDOWN      => _scrollY + pageHeight,
            NativeConstants.SB_TOP           => 0,
            NativeConstants.SB_BOTTOM        => maxScroll,
            NativeConstants.SB_THUMBTRACK    => GetThumbTrackPos(NativeConstants.SB_VERT),
            NativeConstants.SB_THUMBPOSITION => GetThumbTrackPos(NativeConstants.SB_VERT),
            _                                => _scrollY,
        };

        ScrollToY(Math.Clamp(newY, 0, maxScroll));
        return IntPtr.Zero;
    }

    private IntPtr HandleHScroll(IntPtr wParam)
    {
        if (!HorizontalScrollEnabled || Handle == IntPtr.Zero) return IntPtr.Zero;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int pageWidth = clientRect.Width;
        int maxScroll = Math.Max(0, _contentWidth - pageWidth);

        int request = LowWord(wParam);
        int newX = request switch
        {
            NativeConstants.SB_LINEUP        => _scrollX - LineScrollAmount,
            NativeConstants.SB_LINEDOWN      => _scrollX + LineScrollAmount,
            NativeConstants.SB_PAGEUP        => _scrollX - pageWidth,
            NativeConstants.SB_PAGEDOWN      => _scrollX + pageWidth,
            NativeConstants.SB_TOP           => 0,
            NativeConstants.SB_BOTTOM        => maxScroll,
            NativeConstants.SB_THUMBTRACK    => GetThumbTrackPos(NativeConstants.SB_HORZ),
            NativeConstants.SB_THUMBPOSITION => GetThumbTrackPos(NativeConstants.SB_HORZ),
            _                                => _scrollX,
        };

        ScrollToX(Math.Clamp(newX, 0, maxScroll));
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseWheel(IntPtr wParam)
    {
        if (!VerticalScrollEnabled || Handle == IntPtr.Zero) return IntPtr.Zero;

        int delta = HighWord(wParam);
        int lines = (delta / NativeConstants.WHEEL_DELTA) * WheelLinesPerDetent;
        int scrollAmount = lines * LineScrollAmount;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int maxScroll = Math.Max(0, _contentHeight - clientRect.Height);
        ScrollToY(Math.Clamp(_scrollY - scrollAmount, 0, maxScroll));
        return IntPtr.Zero;
    }

    // ── Scroll position helpers ───────────────────────────────────────────────

    private int GetThumbTrackPos(int bar)
    {
        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = NativeConstants.SIF_TRACKPOS,
        };
        NativeMethods.GetScrollInfo(Handle, bar, ref si);
        return si.nTrackPos;
    }

    private void ScrollToY(int newY)
    {
        if (newY == _scrollY) return;

        int dy = _scrollY - newY;
        _scrollY = newY;

        UpdateScrollBarPosition(NativeConstants.SB_VERT, _scrollY);
        ApplyScrollOffset(0, dy);
    }

    private void ScrollToX(int newX)
    {
        if (newX == _scrollX) return;

        int dx = _scrollX - newX;
        _scrollX = newX;

        UpdateScrollBarPosition(NativeConstants.SB_HORZ, _scrollX);
        ApplyScrollOffset(dx, 0);
    }

    // Shift already-rendered pixels and invalidate the exposed strip.
    private void ApplyScrollOffset(int dx, int dy)
    {
        const uint SW_INVALIDATE = 0x0002;
        const uint SW_ERASE = 0x0004;
        NativeMethods.ScrollWindowEx(Handle, dx, dy, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, SW_INVALIDATE | SW_ERASE);
        RepositionChildren();
    }

    // ── Layout overrides ──────────────────────────────────────────────────────

    protected override void OnResize()
    {
        base.OnResize();
        // base.OnResize() calls PerformLayout via ContainerControl; we also need to
        // refresh scroll info because the page size (viewport) changed.
        UpdateScrollInfo();
    }

    // Called by ContainerControl.Add / Remove via PerformLayout, and on resize.
    public new void PerformLayout()
    {
        if (Layout is null || Handle == IntPtr.Zero) return;

        // Measure content in unbounded space so we know the true content size.
        var unbounded = new Size(
            HorizontalScrollEnabled ? int.MaxValue : int.MaxValue,
            VerticalScrollEnabled   ? int.MaxValue : int.MaxValue);

        _contentWidth  = 0;
        _contentHeight = 0;

        foreach (var child in Children)
        {
            if (!child.Visible) continue;
            var desired = child.MeasureOverride(unbounded);
            var m = child.Margin;
            _contentWidth  = Math.Max(_contentWidth,  desired.Width  + m.Horizontal);
            _contentHeight = Math.Max(_contentHeight, desired.Height + m.Vertical);
        }

        // Add padding to content dimensions when a layout is set.
        // StackLayout will include padding in Measure, but we ask it separately.
        // For simplicity, use the layout's own Measure result for content size.
        NativeMethods.GetClientRect(Handle, out var clientRect);
        var viewSize = new Size(clientRect.Width, clientRect.Height);

        var measured = Layout.Measure(Children, new Size(int.MaxValue, int.MaxValue), Padding);
        _contentWidth  = Math.Max(measured.Width,  0);
        _contentHeight = Math.Max(measured.Height, 0);

        // Arrange children offset by the current scroll position.
        var layoutBounds = new Rectangle(-_scrollX, -_scrollY, Math.Max(_contentWidth, viewSize.Width), Math.Max(_contentHeight, viewSize.Height));
        Layout.Arrange(Children, layoutBounds, Padding);

        UpdateScrollInfo();
    }

    // Reposition children to reflect the current _scrollX/_scrollY without
    // re-measuring — used after scrolling so we don't recalculate content size.
    private void RepositionChildren()
    {
        if (Layout is null || Handle == IntPtr.Zero) return;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        var viewSize = new Size(clientRect.Width, clientRect.Height);

        var layoutBounds = new Rectangle(-_scrollX, -_scrollY, Math.Max(_contentWidth, viewSize.Width), Math.Max(_contentHeight, viewSize.Height));
        Layout.Arrange(Children, layoutBounds, Padding);
    }

    // ── Native scrollbar state ────────────────────────────────────────────────

    private void UpdateScrollInfo()
    {
        if (Handle == IntPtr.Zero) return;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int viewW = clientRect.Width;
        int viewH = clientRect.Height;

        if (VerticalScrollEnabled)
        {
            var si = new SCROLLINFO
            {
                cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
                fMask  = NativeConstants.SIF_RANGE | NativeConstants.SIF_PAGE | NativeConstants.SIF_POS,
                nMin   = 0,
                nMax   = Math.Max(_contentHeight - 1, 0),
                nPage  = (uint)Math.Max(viewH, 0),
                nPos   = _scrollY,
            };
            NativeMethods.SetScrollInfo(Handle, NativeConstants.SB_VERT, ref si, true);

            // Clamp scrollY if content shrank (e.g. after removing children).
            int maxScroll = Math.Max(0, _contentHeight - viewH);
            if (_scrollY > maxScroll)
            {
                _scrollY = maxScroll;
                UpdateScrollBarPosition(NativeConstants.SB_VERT, _scrollY);
                RepositionChildren();
            }
        }

        if (HorizontalScrollEnabled)
        {
            var si = new SCROLLINFO
            {
                cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
                fMask  = NativeConstants.SIF_RANGE | NativeConstants.SIF_PAGE | NativeConstants.SIF_POS,
                nMin   = 0,
                nMax   = Math.Max(_contentWidth - 1, 0),
                nPage  = (uint)Math.Max(viewW, 0),
                nPos   = _scrollX,
            };
            NativeMethods.SetScrollInfo(Handle, NativeConstants.SB_HORZ, ref si, true);

            int maxScroll = Math.Max(0, _contentWidth - viewW);
            if (_scrollX > maxScroll)
            {
                _scrollX = maxScroll;
                UpdateScrollBarPosition(NativeConstants.SB_HORZ, _scrollX);
                RepositionChildren();
            }
        }
    }

    private void UpdateScrollBarPosition(int bar, int pos)
    {
        if (Handle == IntPtr.Zero) return;

        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask  = NativeConstants.SIF_POS,
            nPos   = pos,
        };
        NativeMethods.SetScrollInfo(Handle, bar, ref si, true);
    }

    // ── Handle lifecycle ──────────────────────────────────────────────────────

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        PerformLayout();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        GdiPlusRenderer.FillRectangle(
            e.Graphics, 0, 0, e.ClipBounds.Width, e.ClipBounds.Height,
            Tokens.Background);
    }

    // ── Win32 helpers ─────────────────────────────────────────────────────────

    private static int LowWord(IntPtr value)  => unchecked((short)(long)value);
    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}
