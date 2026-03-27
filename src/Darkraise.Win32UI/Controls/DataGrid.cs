namespace Darkraise.Win32UI.Controls;

using System.Collections;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class DataGrid : Control
{
    private IList? _itemsSource;
    private int _selectedIndex = -1;
    private int _hoveredRow = -1;
    private int _scrollY;
    private int _contentHeight;

    private const int WheelLinesPerDetent = 3;
    private const int LineScrollAmount = 20;
    private const int CellPaddingH = 8;
    private const int SortArrowSize = 6;

    public List<DataGridColumn> Columns { get; } = [];

    public IList? ItemsSource
    {
        get => _itemsSource;
        set
        {
            _itemsSource = value;
            _selectedIndex = -1;
            _hoveredRow = -1;
            _scrollY = 0;
            UpdateScrollInfo();
            Invalidate();
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int count = _itemsSource?.Count ?? 0;
            var clamped = value < 0 || value >= count ? -1 : value;
            if (_selectedIndex == clamped) return;
            _selectedIndex = clamped;
            Invalidate();
            SelectionChanged?.Invoke(_selectedIndex);
        }
    }

    public object? SelectedItem => _selectedIndex >= 0 && _itemsSource is not null && _selectedIndex < _itemsSource.Count
        ? _itemsSource[_selectedIndex]
        : null;

    public int RowHeight { get; set; } = 36;
    public int HeaderHeight { get; set; } = 36;
    public bool IsSortable { get; set; } = true;

    public event Action<int>? SelectionChanged;
    public event Action<DataGridColumn, SortDirection>? SortChanged;

    protected override string GetWindowClassName() => "DarkraiseDataGrid";

    protected override uint GetWindowStyle() =>
        base.GetWindowStyle() | NativeConstants.WS_VSCROLL;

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

    // ── Painting ──

    protected override void OnPaint(PaintEventArgs e)
    {
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        // Background
        GdiPlusRenderer.FillRectangle(e.Graphics, 0, 0, w, h, Tokens.Background);

        var colWidths = CalculateColumnWidths(w);

        DrawHeader(e.Graphics, colWidths, w);
        DrawRows(e.Graphics, colWidths, w, h);

        // Outer border
        GdiPlusRenderer.DrawRectangle(e.Graphics, 0, 0, w - 1, h - 1, Tokens.Border);
    }

    private void DrawHeader(IntPtr graphics, int[] colWidths, int totalWidth)
    {
        // Header background
        GdiPlusRenderer.FillRectangle(graphics, 0, 0, totalWidth, HeaderHeight, Tokens.Surface2);

        int x = 0;
        for (int c = 0; c < Columns.Count && c < colWidths.Length; c++)
        {
            var col = Columns[c];
            int cw = colWidths[c];

            // Header text
            Renderer.DrawText(graphics, col.Header, Tokens.Foreground,
                x + CellPaddingH, 0, cw - CellPaddingH * 2 - (col.SortDirection.HasValue ? SortArrowSize + 4 : 0), HeaderHeight,
                Tokens.FontSizeMd, Tokens.FontWeightMedium,
                hAlign: 0, vAlign: 1);

            // Sort indicator
            if (col.SortDirection.HasValue)
                DrawSortArrow(graphics, x + cw - CellPaddingH - SortArrowSize, HeaderHeight / 2, col.SortDirection.Value);

            // Column separator
            if (c < Columns.Count - 1)
                GdiPlusRenderer.DrawLine(graphics, x + cw, 0, x + cw, HeaderHeight, Tokens.Border);

            x += cw;
        }

        // Header bottom border
        GdiPlusRenderer.DrawLine(graphics, 0, HeaderHeight, totalWidth, HeaderHeight, Tokens.Border);
    }

    private void DrawSortArrow(IntPtr graphics, int x, int centerY, SortDirection direction)
    {
        int half = SortArrowSize / 2;

        if (direction == SortDirection.Ascending)
        {
            // Up arrow: three lines forming a triangle
            GdiPlusRenderer.DrawLine(graphics, x, centerY + half, x + half, centerY - half, Tokens.ForegroundMuted, 1.5f);
            GdiPlusRenderer.DrawLine(graphics, x + half, centerY - half, x + SortArrowSize, centerY + half, Tokens.ForegroundMuted, 1.5f);
        }
        else
        {
            // Down arrow
            GdiPlusRenderer.DrawLine(graphics, x, centerY - half, x + half, centerY + half, Tokens.ForegroundMuted, 1.5f);
            GdiPlusRenderer.DrawLine(graphics, x + half, centerY + half, x + SortArrowSize, centerY - half, Tokens.ForegroundMuted, 1.5f);
        }
    }

    private void DrawRows(IntPtr graphics, int[] colWidths, int totalWidth, int totalHeight)
    {
        if (_itemsSource is null || _itemsSource.Count == 0) return;

        int dataAreaHeight = totalHeight - HeaderHeight;
        if (dataAreaHeight <= 0) return;

        // Clip to data area
        var state = GdiPlusRenderer.SaveState(graphics);
        GdiPlusRenderer.SetClip(graphics, 0, HeaderHeight + 1, totalWidth, dataAreaHeight - 1);

        int firstVisible = _scrollY / RowHeight;
        int lastVisible = (_scrollY + dataAreaHeight) / RowHeight;

        for (int i = firstVisible; i <= lastVisible && i < _itemsSource.Count; i++)
        {
            int rowY = HeaderHeight + i * RowHeight - _scrollY;
            var item = _itemsSource[i];
            bool isSelected = i == _selectedIndex;
            bool isHovered = i == _hoveredRow && !isSelected;
            bool isAlternate = i % 2 == 1;

            // Row background
            if (isSelected)
                GdiPlusRenderer.FillRectangle(graphics, 0, rowY, totalWidth, RowHeight, Tokens.Primary.Hover);
            else if (isHovered)
                GdiPlusRenderer.FillRectangle(graphics, 0, rowY, totalWidth, RowHeight, Tokens.Surface2);
            else if (isAlternate)
                GdiPlusRenderer.FillRectangle(graphics, 0, rowY, totalWidth, RowHeight, Tokens.Surface1);

            // Cell text
            int x = 0;
            for (int c = 0; c < Columns.Count && c < colWidths.Length; c++)
            {
                var col = Columns[c];
                int cw = colWidths[c];

                if (item is not null && col.ValueGetter is not null)
                {
                    var text = col.ValueGetter(item);
                    var textColor = isSelected ? Tokens.Primary.Foreground : Tokens.Foreground;
                    Renderer.DrawText(graphics, text, textColor,
                        x + CellPaddingH, rowY, cw - CellPaddingH * 2, RowHeight,
                        Tokens.FontSizeMd, Tokens.FontWeightNormal,
                        hAlign: 0, vAlign: 1);
                }

                // Column separator
                if (c < Columns.Count - 1)
                    GdiPlusRenderer.DrawLine(graphics, x + cw, rowY, x + cw, rowY + RowHeight, Tokens.Border);

                x += cw;
            }
        }

        GdiPlusRenderer.RestoreState(graphics, state);
    }

    // ── Column width calculation ──

    private int[] CalculateColumnWidths(int totalWidth)
    {
        if (Columns.Count == 0) return [];

        var widths = new int[Columns.Count];
        int fixedTotal = 0;
        int flexTotal = 0;

        for (int i = 0; i < Columns.Count; i++)
        {
            if (Columns[i].Flex > 0)
                flexTotal += Columns[i].Flex;
            else
                fixedTotal += Columns[i].Width;
        }

        int remaining = Math.Max(0, totalWidth - fixedTotal);

        for (int i = 0; i < Columns.Count; i++)
        {
            widths[i] = Columns[i].Flex > 0 && flexTotal > 0
                ? remaining * Columns[i].Flex / flexTotal
                : Columns[i].Width;
        }

        return widths;
    }

    // ── Hit testing ──

    private int RowFromY(int y) => (y - HeaderHeight + _scrollY) / RowHeight;

    private int ColumnFromX(int x, int[] colWidths)
    {
        int cx = 0;
        for (int c = 0; c < colWidths.Length; c++)
        {
            cx += colWidths[c];
            if (x < cx) return c;
        }
        return -1;
    }

    // ── Mouse interaction ──

    protected override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        if (y <= HeaderHeight)
        {
            if (_hoveredRow != -1)
            {
                _hoveredRow = -1;
                Invalidate();
            }
            return;
        }

        int row = RowFromY(y);
        int count = _itemsSource?.Count ?? 0;
        int newHovered = row >= 0 && row < count ? row : -1;

        if (newHovered != _hoveredRow)
        {
            _hoveredRow = newHovered;
            Invalidate();
        }
    }

    protected override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_hoveredRow != -1)
        {
            _hoveredRow = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        NativeMethods.SetFocus(Handle);

        if (button != MouseButton.Left) return;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        var colWidths = CalculateColumnWidths(clientRect.Width);

        if (y <= HeaderHeight)
        {
            // Header click — sort
            if (!IsSortable) return;

            int col = ColumnFromX(x, colWidths);
            if (col < 0 || col >= Columns.Count) return;

            var column = Columns[col];
            if (!column.Sortable) return;

            // Clear sort on other columns
            foreach (var c in Columns)
            {
                if (c != column) c.SortDirection = null;
            }

            // Cycle: None → Ascending → Descending → None
            column.SortDirection = column.SortDirection switch
            {
                null => Controls.SortDirection.Ascending,
                Controls.SortDirection.Ascending => Controls.SortDirection.Descending,
                Controls.SortDirection.Descending => null,
                _ => null,
            };

            Invalidate();

            if (column.SortDirection.HasValue)
                SortChanged?.Invoke(column, column.SortDirection.Value);
        }
        else
        {
            // Data row click — select
            int row = RowFromY(y);
            int count = _itemsSource?.Count ?? 0;
            if (row >= 0 && row < count)
                SelectedIndex = row;
        }
    }

    // ── Keyboard interaction ──

    protected override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        int count = _itemsSource?.Count ?? 0;
        if (count == 0) return;

        switch (keyCode)
        {
            case 0x28: // VK_DOWN
                if (_selectedIndex < count - 1)
                    SelectedIndex = _selectedIndex + 1;
                else if (_selectedIndex < 0)
                    SelectedIndex = 0;
                EnsureVisible(_selectedIndex);
                break;

            case 0x26: // VK_UP
                if (_selectedIndex > 0)
                    SelectedIndex = _selectedIndex - 1;
                EnsureVisible(_selectedIndex);
                break;

            case 0x24: // VK_HOME
                SelectedIndex = 0;
                EnsureVisible(0);
                break;

            case 0x23: // VK_END
                SelectedIndex = count - 1;
                EnsureVisible(count - 1);
                break;
        }
    }

    private void EnsureVisible(int index)
    {
        if (index < 0 || Handle == IntPtr.Zero) return;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int dataAreaHeight = clientRect.Height - HeaderHeight;
        if (dataAreaHeight <= 0) return;

        int itemTop = index * RowHeight;
        int itemBottom = itemTop + RowHeight;

        int maxScroll = Math.Max(0, _contentHeight - dataAreaHeight);

        if (itemTop < _scrollY)
            ScrollToY(Math.Clamp(itemTop, 0, maxScroll));
        else if (itemBottom > _scrollY + dataAreaHeight)
            ScrollToY(Math.Clamp(itemBottom - dataAreaHeight, 0, maxScroll));
    }

    // ── Scroll handling ──

    private IntPtr HandleVScroll(IntPtr wParam)
    {
        if (Handle == IntPtr.Zero) return IntPtr.Zero;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int dataAreaHeight = clientRect.Height - HeaderHeight;
        int maxScroll = Math.Max(0, _contentHeight - dataAreaHeight);

        int request = LowWord(wParam);
        int newY = request switch
        {
            NativeConstants.SB_LINEUP => _scrollY - LineScrollAmount,
            NativeConstants.SB_LINEDOWN => _scrollY + LineScrollAmount,
            NativeConstants.SB_PAGEUP => _scrollY - dataAreaHeight,
            NativeConstants.SB_PAGEDOWN => _scrollY + dataAreaHeight,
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
        int dataAreaHeight = clientRect.Height - HeaderHeight;
        int maxScroll = Math.Max(0, _contentHeight - dataAreaHeight);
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

        int count = _itemsSource?.Count ?? 0;
        _contentHeight = count * RowHeight;

        NativeMethods.GetClientRect(Handle, out var clientRect);
        int dataAreaHeight = clientRect.Height - HeaderHeight;

        var si = new SCROLLINFO
        {
            cbSize = (uint)Marshal.SizeOf<SCROLLINFO>(),
            fMask = NativeConstants.SIF_RANGE | NativeConstants.SIF_PAGE | NativeConstants.SIF_POS,
            nMin = 0,
            nMax = Math.Max(_contentHeight - 1, 0),
            nPage = (uint)Math.Max(dataAreaHeight, 0),
            nPos = _scrollY,
        };
        NativeMethods.SetScrollInfo(Handle, NativeConstants.SB_VERT, ref si, true);

        int maxScroll = Math.Max(0, _contentHeight - dataAreaHeight);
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

    // ── Focus ──

    protected override void OnGotFocus() { base.OnGotFocus(); Invalidate(); }
    protected override void OnLostFocus() { base.OnLostFocus(); Invalidate(); }

    // ── Layout ──

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        UpdateScrollInfo();
    }

    protected override void OnResize()
    {
        base.OnResize();
        UpdateScrollInfo();
    }

    public override Size MeasureOverride(Size available)
    {
        int count = _itemsSource?.Count ?? 0;
        int defaultRows = Math.Min(count, 8);
        var h = Height > 0 ? Height : HeaderHeight + Math.Max(defaultRows * RowHeight, RowHeight * 3);
        var w = Width > 0 ? Width : Math.Min(400, available.Width);
        return new Size(w, h);
    }

    protected override void OnThemeChanged()
    {
        base.OnThemeChanged();
        UpdateScrollInfo();
    }

    // ── Win32 helpers ──

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);
    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}
