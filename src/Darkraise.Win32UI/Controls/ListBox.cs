namespace Darkraise.Win32UI.Controls;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ListBox : Control
{
    public ListBox() { Focusable = true; UsesBoxModel = true; }

    private readonly List<string> _items = [];
    private readonly HashSet<int> _selectedIndices = [];
    private int _selectedIndex = -1;
    private int _hoveredIndex = -1;

    // Scroll state
    private int _scrollY;
    private int _contentHeight;

    private const int WheelLinesPerDetent = 3;
    private const int LineScrollAmount = 20;

    public List<string> Items => _items;
    public HashSet<int> SelectedIndices => _selectedIndices;

    public ListSelectionMode SelectionMode { get; set; } = ListSelectionMode.Single;
    public bool ShowBorder { get; set; } = true;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            var clamped = value < 0 || value >= _items.Count ? -1 : value;
            if (_selectedIndex == clamped) return;
            _selectedIndex = clamped;

            if (SelectionMode == ListSelectionMode.Single)
            {
                _selectedIndices.Clear();
                if (clamped >= 0) _selectedIndices.Add(clamped);
            }

            Invalidate();
            SelectionChanged?.Invoke(_selectedIndex);
        }
    }

    public string? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _items.Count
        ? _items[_selectedIndex]
        : null;

    public event Action<int>? SelectionChanged;

    protected override string GetWindowClassName() => "DarkraiseListBox";

    protected override uint GetWindowStyle() =>
        base.GetWindowStyle() | NativeConstants.WS_VSCROLL;

    // ── Box Model ──

    protected override BoxStyle ComputeBoxStyle()
    {
        var border = ShowBorder ? (IsFocused ? Tokens.BorderFocus : Tokens.Border) : (Color?)null;
        return new BoxStyle
        {
            Background = ShowBorder ? Tokens.Background : (Color?)null,
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            Radius = new CornerRadius(ShowBorder ? Tokens.RadiusMd : 0),
            FocusRing = IsFocused && ShowBorder ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var itemHeight = Tokens.ControlHeight;
        var padding = Tokens.SpacingSm + 2;

        // Clip to content area
        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, w, h);

        // Items
        int firstVisible = _scrollY / itemHeight;
        int lastVisible = (_scrollY + h) / itemHeight;

        for (int i = firstVisible; i <= lastVisible && i < _items.Count; i++)
        {
            var itemY = contentArea.Y + i * itemHeight - _scrollY;
            var isSelected = _selectedIndices.Contains(i);
            var isHovered = i == _hoveredIndex && !isSelected;

            // Row background
            if (isSelected)
                ctx.FillRectangle(contentArea.X, itemY, w, itemHeight, Tokens.Primary.Base);
            else if (isHovered)
                ctx.FillRectangle(contentArea.X, itemY, w, itemHeight, Tokens.Surface2);

            // Text
            var textColor = isSelected ? Tokens.Primary.Foreground : Tokens.Foreground;
            Renderer.DrawText(ctx, _items[i], textColor,
                contentArea.X + padding, itemY, w - padding * 2, itemHeight,
                Tokens.FontSizeMd, Tokens.FontWeightNormal,
                hAlign: 0, vAlign: 1);
        }

        ctx.RestoreState(state);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND fallback: paint box chrome manually then interior content
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;
        var radius = style.Radius.Uniform;

        if (style.Background.HasValue && style.BorderColor.HasValue)
            e.Context.FillRoundedRectWithBorder(0, 0, w, h, radius,
                style.Background.Value, style.BorderColor.Value, style.BorderWidth);
        else if (style.Background.HasValue)
            e.Context.FillRoundedRect(0, 0, w, h, radius, style.Background.Value);
        else
            e.Context.FillRectangle(0, 0, w, h, GetInheritedBackground());

        // Clip interior for rounded corners when border is shown
        var state = e.Context.SaveState();
        if (ShowBorder && radius > 0)
        {
            using var clipPath = e.Context.CreatePath();
            clipPath.AddRoundedRect(1, 1, w - 2, h - 2, Math.Max(radius - 1, 0));
            e.Context.SetClipPath(clipPath);
        }

        OnPaintContent(e.Context, new Layout.Rectangle(0, 0, w, h));

        e.Context.RestoreState(state);

        // Focus ring
        if (style.FocusRing is { } ring)
            e.Context.DrawRoundedRect(-ring.Offset, -ring.Offset,
                w + ring.Offset * 2, h + ring.Offset * 2,
                radius + ring.Offset, ring.Color, ring.Width);
    }

    // ── Message routing ──

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        return msg switch
        {
            NativeConstants.WM_VSCROLL => HandleVScroll(wParam),
            NativeConstants.WM_MOUSEWHEEL => HandleMouseWheel(wParam),
            _ => base.HandleMessage(msg, wParam, lParam),
        };
    }

    // ── Scroll handling ──

    private IntPtr HandleVScroll(IntPtr wParam)
    {
        if (Handle == IntPtr.Zero) return IntPtr.Zero;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int pageHeight = clientRect.Height;
        int maxScroll = Math.Max(0, _contentHeight - pageHeight);

        int request = LowWord(wParam);
        int newY = request switch
        {
            NativeConstants.SB_LINEUP => _scrollY - LineScrollAmount,
            NativeConstants.SB_LINEDOWN => _scrollY + LineScrollAmount,
            NativeConstants.SB_PAGEUP => _scrollY - pageHeight,
            NativeConstants.SB_PAGEDOWN => _scrollY + pageHeight,
            NativeConstants.SB_TOP => 0,
            NativeConstants.SB_BOTTOM => maxScroll,
            NativeConstants.SB_THUMBTRACK => GetThumbTrackPos(),
            NativeConstants.SB_THUMBPOSITION => GetThumbTrackPos(),
            _ => _scrollY,
        };

        ScrollToY(Math.Clamp(newY, 0, maxScroll));
        return IntPtr.Zero;
    }

    private IntPtr HandleMouseWheel(IntPtr wParam)
    {
        if (Handle == IntPtr.Zero) return IntPtr.Zero;

        int delta = HighWord(wParam);
        int lines = (delta / NativeConstants.WHEEL_DELTA) * WheelLinesPerDetent;
        int scrollAmount = lines * LineScrollAmount;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int maxScroll = Math.Max(0, _contentHeight - clientRect.Height);
        ScrollToY(Math.Clamp(_scrollY - scrollAmount, 0, maxScroll));
        return IntPtr.Zero;
    }

    private int GetThumbTrackPos()
    {
        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = NativeConstants.SIF_TRACKPOS,
        };
        NativeMethods.GetScrollInfo(Handle, NativeConstants.SB_VERT, ref si);
        return si.nTrackPos;
    }

    private void ScrollToY(int newY)
    {
        if (newY == _scrollY) return;
        _scrollY = newY;
        UpdateScrollBarPosition();
        Invalidate();
    }

    private void UpdateScrollInfo()
    {
        if (Handle == IntPtr.Zero) return;

        _contentHeight = _items.Count * Tokens.ControlHeight;
        NativeMethods.GetClientRect(Handle, out var clientRect);

        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = NativeConstants.SIF_RANGE | NativeConstants.SIF_PAGE | NativeConstants.SIF_POS,
            nMin = 0,
            nMax = Math.Max(_contentHeight - 1, 0),
            nPage = (uint)Math.Max(clientRect.Height, 0),
            nPos = _scrollY,
        };
        NativeMethods.SetScrollInfo(Handle, NativeConstants.SB_VERT, ref si, true);

        int maxScroll = Math.Max(0, _contentHeight - clientRect.Height);
        if (_scrollY > maxScroll)
        {
            _scrollY = maxScroll;
            UpdateScrollBarPosition();
        }
    }

    private void UpdateScrollBarPosition()
    {
        if (Handle == IntPtr.Zero) return;

        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = NativeConstants.SIF_POS,
            nPos = _scrollY,
        };
        NativeMethods.SetScrollInfo(Handle, NativeConstants.SB_VERT, ref si, true);
    }

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        var itemHeight = Tokens.ControlHeight;
        var index = (y + _scrollY) / itemHeight;
        var newHovered = index >= 0 && index < _items.Count ? index : -1;

        if (newHovered != _hoveredIndex)
        {
            _hoveredIndex = newHovered;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        NativeMethods.SetFocus(Handle);
    }

    protected internal override void OnClick()
    {
        base.OnClick();

        if (_hoveredIndex < 0 || _hoveredIndex >= _items.Count) return;

        if (SelectionMode == ListSelectionMode.Multiple)
        {
            if (_selectedIndices.Contains(_hoveredIndex))
                _selectedIndices.Remove(_hoveredIndex);
            else
                _selectedIndices.Add(_hoveredIndex);

            _selectedIndex = _hoveredIndex;
            Invalidate();
            SelectionChanged?.Invoke(_selectedIndex);
        }
        else
        {
            SelectedIndex = _hoveredIndex;
        }
    }

    protected internal override void OnMouseEnter() { base.OnMouseEnter(); Invalidate(); }

    // ── Keyboard interaction ──

    protected internal override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        switch (keyCode)
        {
            case 0x28: // VK_DOWN
                if (_selectedIndex < _items.Count - 1)
                {
                    if (SelectionMode == ListSelectionMode.Single)
                        SelectedIndex = _selectedIndex + 1;
                    else
                        MoveSelectionTo(_selectedIndex + 1);
                }
                EnsureVisible(_selectedIndex);
                break;

            case 0x26: // VK_UP
                if (_selectedIndex > 0)
                {
                    if (SelectionMode == ListSelectionMode.Single)
                        SelectedIndex = _selectedIndex - 1;
                    else
                        MoveSelectionTo(_selectedIndex - 1);
                }
                EnsureVisible(_selectedIndex);
                break;

            case 0x20: // VK_SPACE
                if (SelectionMode == ListSelectionMode.Multiple && _selectedIndex >= 0)
                {
                    if (_selectedIndices.Contains(_selectedIndex))
                        _selectedIndices.Remove(_selectedIndex);
                    else
                        _selectedIndices.Add(_selectedIndex);
                    Invalidate();
                    SelectionChanged?.Invoke(_selectedIndex);
                }
                break;
        }
    }

    private void MoveSelectionTo(int index)
    {
        _selectedIndex = index;
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

    private void EnsureVisible(int index)
    {
        if (index < 0 || Handle == IntPtr.Zero) return;

        var itemHeight = Tokens.ControlHeight;
        NativeMethods.GetClientRect(Handle, out var clientRect);
        int viewHeight = clientRect.Height;

        int itemTop = index * itemHeight;
        int itemBottom = itemTop + itemHeight;

        if (itemTop < _scrollY)
            ScrollToY(itemTop);
        else if (itemBottom > _scrollY + viewHeight)
            ScrollToY(itemBottom - viewHeight);
    }

    // ── Focus ──

    protected internal override void OnGotFocus() { base.OnGotFocus(); InvalidateBoxStyle(); }
    protected internal override void OnLostFocus() { base.OnLostFocus(); InvalidateBoxStyle(); }

    // ── Layout ──

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();

        // "DarkMode_Explorer" gives dark-themed scrollbars on Windows 10/11
        var isDark = Theming.ThemeManager.Theme == Theming.AppTheme.Dark;
        NativeMethods.SetWindowTheme(Handle, isDark ? "DarkMode_Explorer" : "Explorer", null);

        UpdateScrollInfo();
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        UpdateScrollInfo();
    }

    public override Size MeasureOverride(Size available)
    {
        var itemHeight = Tokens.ControlHeight;
        var defaultVisibleItems = Math.Min(_items.Count, 6);
        var h = Height > 0 ? Height : Math.Max(defaultVisibleItems * itemHeight, itemHeight * 3);
        var w = Width > 0 ? Width : Math.Min(200, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
        UpdateScrollInfo();
    }

    // ── Win32 helpers ──

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);
    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}
