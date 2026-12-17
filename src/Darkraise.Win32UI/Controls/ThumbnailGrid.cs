namespace Darkraise.Win32UI.Controls;

using Darkraise.Assets;
using Darkraise.Imaging.Pixels;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>How a <see cref="ThumbnailGrid"/> lays its items out.</summary>
public enum ThumbnailGridView
{
    /// <summary>Tiles in columns: the thumbnail above the name.</summary>
    Grid,

    /// <summary>One compact row per item: a small thumbnail, the name and a detail text.</summary>
    List,
}

/// <summary>
/// A virtualised grid of thumbnails over any number of items. The host gives the item count, a label per index and a
/// loader; the control realises only the cells near the viewport and asks for their thumbnails.
/// </summary>
public partial class ThumbnailGrid : Control, IScrollable, IFrameTickable
{
    /// <summary>The smallest <see cref="ThumbnailSize"/>.</summary>
    public const int MinThumbnailSize = 32;

    /// <summary>The largest <see cref="ThumbnailSize"/>.</summary>
    public const int MaxThumbnailSize = 512;

    [ThemeExempt(
        "design-system §13.1: unbounded available space is a first-class state, so a grid with no size and no bound "
            + "reports this box (about four 64px tiles across, three rows down); a bounded slot takes the smaller of it"
    )]
    private const int DefaultWidth = 400;

    [ThemeExempt("design-system §13.1: the height of the unbounded default box; see DefaultWidth")]
    private const int DefaultHeight = 300;

    [ThemeExempt(
        "the thumbnail well's inset inside a compact list row (profile 2026-12-09 'Fixed small rows'): half of "
            + "SpacingXs, so the default 22px ListRowHeight keeps an 18px well, the 16px §8 glyph with a 1px margin"
    )]
    private const int ListInset = 2;

    private const int RequestDelayMs = 60;

    [ThemeExempt(
        "a wheel distance, not a paint size: one notch scrolls a row of tiles, but never less than the 60px the "
            + "framework's other lists move per notch (ListBox and DataGrid: three 20px lines)"
    )]
    private const int MinWheelNotch = 60;

    [ThemeExempt(
        "the failed glyph is half its well, clamped: 12px keeps it legible in the 18px list well (§3.2's floor for a "
            + "functional glyph scaled to the compact row), and 48px is §3.2's ceiling for large illustrative art"
    )]
    private const int MinGlyphSide = 12;

    [ThemeExempt("design-system §3.2: 48px, the ceiling of large (32–48px) illustrative glyph art; see MinGlyphSide")]
    private const int MaxGlyphSide = 48;

    private const int VkControl = 0x11;
    private const int VkShift = 0x10;
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkA = 0x41;

    private const string NoThumbnail = "No thumbnail was produced.";
    private const string RequestCancelled = "The thumbnail request was cancelled.";
    private const string WrongFormat = "The thumbnail is not in the preview pixel format.";

    // A thumbnail is asked for at one of these sizes, so nearby thumbnail sizes share what the host has cached.
    private static readonly int[] RequestSizes = [64, 128, 256, 512];
    private static readonly int[] SizeSteps = [32, 48, 64, 96, 128, 192, 256, 384, 512];

    internal static Func<long>? ClockForTests;

    private static long Now => ClockForTests?.Invoke() ?? Environment.TickCount64;

    // It realises cells and asks for their thumbnails from its paint, as the other virtualised lists do.
    internal override bool AllowsPaintCulling => false;

    private readonly SmoothScroller _scroller = new();
    private readonly ScrollbarPainter _scrollbar = new();
    private readonly Dictionary<int, Cell> _cells = [];
    private readonly List<int> _released = [];
    private IndexRangeSet _selection = new();
    private int _itemCount;
    private ThumbnailGridView _view;
    private int _thumbnailSize = 128;
    private int _current = -1;
    private int _anchor = -1;
    private int _hovered = -1;
    private bool _isBusy;
    private bool _showBorder = true;
    private bool _suppressClick;
    private long _thumbnailCacheBudgetBytes = 256L * 1024 * 1024;

    public long ThumbnailCacheBudgetBytes
    {
        get => _thumbnailCacheBudgetBytes;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (_thumbnailCacheBudgetBytes == value)
                return;
            _thumbnailCacheBudgetBytes = value;
            Reload();
        }
    }

    public long ThumbnailCacheBytes => _cells.Values.Sum(cell => cell.Pixels?.LongLength ?? 0);

    // Set when what is under a resting pointer may have changed (a wheel ease, a new view or thumbnail size) and
    // consumed by the frame tick once the scroll has settled.
    private bool _pendingHoverRefresh;
    private long _lastClickTick;
    private int _lastClickIndex = -1;
    private Tooltip? _tooltip;
    private int _tooltipIndex = -1;

    public ThumbnailGrid()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    /// <summary>The number of items. Lowering it drops the selection past the new end.</summary>
    public int ItemCount
    {
        get => _itemCount;
        set
        {
            int count = Math.Max(0, value);
            if (count == _itemCount)
                return;
            _itemCount = count;

            foreach (int index in _cells.Keys)
            {
                if (index >= count)
                    _released.Add(index);
            }
            ReleaseListedCells();

            int selected = _selection.Count;
            _selection.ClampTo(count);
            bool changed = _selection.Count != selected;
            if (_current >= count)
                changed |= SetCurrent(-1);
            if (_anchor >= count)
                _anchor = -1;
            if (_hovered >= count)
                SetHovered(-1);

            _scroller.ClampTo(Measure().MaxScroll);
            Invalidate();
            NotifySelection(changed);
        }
    }

    /// <summary>The name shown for an item.</summary>
    public Func<int, string>? ItemLabel { get; set; }

    /// <summary>A secondary text shown at the end of an item's row in <see cref="ThumbnailGridView.List"/>.</summary>
    public Func<int, string?>? ItemDetail { get; set; }

    /// <summary>
    /// The glyph shown in an item's well in place of a thumbnail, or null for an item that has a thumbnail. An item
    /// with a glyph is never passed to <see cref="ThumbnailLoader"/>.
    /// </summary>
    public Func<int, IconKind?>? ItemGlyph { get; set; }

    /// <summary>
    /// Produces an item's thumbnail no larger than the given dimension, in <see cref="AssetPreview.Format"/>. The control
    /// owns the returned pixels, and cancels the token when the item leaves the realised window.
    /// </summary>
    public Func<int, int, CancellationToken, Task<ThumbnailResult>>? ThumbnailLoader { get; set; }

    /// <summary>The layout. Changing it keeps the current item, or else the first visible one, in view.</summary>
    public ThumbnailGridView View
    {
        get => _view;
        set
        {
            if (_view == value)
                return;
            var anchor = CaptureAnchor();
            _view = value;
            RestoreAnchor(anchor);
            RefreshHoverSoon();
            Invalidate();
        }
    }

    /// <summary>
    /// The side of a thumbnail in <see cref="ThumbnailGridView.Grid"/>, clamped to <see cref="MinThumbnailSize"/> and
    /// <see cref="MaxThumbnailSize"/>. Ctrl and the mouse wheel step it.
    /// </summary>
    public int ThumbnailSize
    {
        get => _thumbnailSize;
        set
        {
            int size = Math.Clamp(value, MinThumbnailSize, MaxThumbnailSize);
            if (size == _thumbnailSize)
                return;
            int requested = RequestSize;
            var anchor = CaptureAnchor();
            _thumbnailSize = size;
            if (RequestSize != requested)
                ResetRequests();
            RestoreAnchor(anchor);
            RefreshHoverSoon();
            Invalidate();
            ThumbnailSizeChanged?.Invoke(size);
        }
    }

    /// <summary>Raised with the new <see cref="ThumbnailSize"/> after it changed.</summary>
    public event Action<int>? ThumbnailSizeChanged;

    /// <summary>Whether one item or many can be selected.</summary>
    public ListSelectionMode SelectionMode { get; set; } = ListSelectionMode.One;

    /// <summary>The item keyboard navigation starts from, or -1.</summary>
    public int CurrentIndex => _current;

    /// <summary>The number of selected items.</summary>
    public int SelectedCount => _selection.Count;

    /// <summary>The selected items in ascending order.</summary>
    public IEnumerable<int> SelectedIndices => _selection.Indices;

    /// <summary>Whether an item is selected.</summary>
    public bool IsSelected(int index) => _selection.Contains(index);

    /// <summary>
    /// Selects one item alone, makes it current and scrolls it into view; an index outside the items clears the
    /// selection.
    /// </summary>
    public void Select(int index)
    {
        if (index < 0 || index >= _itemCount)
        {
            ClearSelection();
            return;
        }

        SelectAlone(index);
        EnsureVisible(index);
    }

    /// <summary>
    /// Selects the items from <paramref name="first"/> to <paramref name="last"/>, as a click on the first and a Shift
    /// click on the last do: the last becomes current and is scrolled into view. The part of the range outside the
    /// items is dropped, and a range wholly outside them clears the selection. <see cref="ListSelectionMode.One"/>
    /// selects the last item alone.
    /// </summary>
    public void SelectRange(int first, int last)
    {
        if (Math.Max(first, last) < 0 || Math.Min(first, last) >= _itemCount)
        {
            ClearSelection();
            return;
        }

        first = Math.Clamp(first, 0, _itemCount - 1);
        last = Math.Clamp(last, 0, _itemCount - 1);
        if (SelectionMode == ListSelectionMode.Multiple)
        {
            _anchor = first;
            SelectRangeTo(last);
        }
        else
        {
            SelectAlone(last);
        }

        EnsureVisible(last);
    }

    /// <summary>
    /// Selects exactly the given items and makes <paramref name="current"/> the current item and the start of the
    /// next Shift range, without scrolling: a host restores a selection with it, and calls
    /// <see cref="EnsureVisible"/> when the current item should be shown. Indices outside the items are dropped, and
    /// a current index outside them means none. <see cref="ListSelectionMode.One"/> selects the current item alone
    /// when it is among the given ones, and nothing otherwise.
    /// </summary>
    public void SelectItems(IEnumerable<int> indices, int current)
    {
        ArgumentNullException.ThrowIfNull(indices);
        if (current < 0 || current >= _itemCount)
            current = -1;

        var selection = new IndexRangeSet();
        if (SelectionMode == ListSelectionMode.Multiple)
        {
            foreach (int index in indices)
            {
                if (index >= 0 && index < _itemCount)
                    selection.Add(index);
            }
        }
        else if (current >= 0 && indices.Contains(current))
        {
            selection.Add(current);
        }
        else
        {
            current = -1;
        }

        _anchor = current;
        bool changed = !selection.Ranges.SequenceEqual(_selection.Ranges);
        if (changed)
            _selection = selection;
        changed |= SetCurrent(current);
        NotifySelection(changed);
    }

    /// <summary>Selects every item in <see cref="ListSelectionMode.Multiple"/>.</summary>
    public void SelectAll()
    {
        if (SelectionMode == ListSelectionMode.Multiple && _itemCount > 0)
            NotifySelection(SetSelection(0, _itemCount - 1));
    }

    /// <summary>Clears the selection and the current item.</summary>
    public void ClearSelection()
    {
        _anchor = -1;
        bool changed = _selection.Count > 0;
        _selection.Clear();
        changed |= SetCurrent(-1);
        NotifySelection(changed);
    }

    /// <summary>Raised after the selection or the current item changed.</summary>
    public event Action? SelectionChanged;

    /// <summary>Raised when an item is double-clicked, or Enter is pressed on the current item.</summary>
    public event Action<int>? ItemActivated;

    /// <summary>
    /// Builds the menu for a right-click: the item under the pointer, or -1 for the empty area. Null shows none.
    /// </summary>
    public Func<int, ContextMenu?>? ItemContextMenu { get; set; }

    /// <summary>Raised on a right-click with the item under the pointer, or -1 for the empty area.</summary>
    public event Action<int>? ItemRightClicked;

    /// <summary>The line shown in place of the items when there are none.</summary>
    public string? EmptyText
    {
        get => _emptyText;
        set
        {
            if (_emptyText == value)
                return;
            _emptyText = value;
            Invalidate();
        }
    }

    private string? _emptyText;

    /// <summary>Shows static placeholders in place of the items and ignores input, while the host loads them.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            if (value)
            {
                EndScrollbarDrag();
                SetHovered(-1);
            }
            Invalidate();
        }
    }

    /// <summary>Whether the control draws its own border. Defaults to true.</summary>
    public bool ShowBorder
    {
        get => _showBorder;
        set
        {
            if (_showBorder == value)
                return;
            _showBorder = value;
            InvalidateBoxStyle(animate: false);
            RequestHostLayout();
        }
    }

    /// <summary>Releases every realised cell, so each asks for its label and thumbnail again.</summary>
    public void Reload()
    {
        ReleaseAllCells();
        SyncTooltip();
        Invalidate();
    }

    /// <summary>Releases one item's cell, if it has one, so that it asks for its label and thumbnail again; the others stay as shown.</summary>
    public void Reload(int index)
    {
        if (!_cells.Remove(index, out var cell))
            return;
        cell.Dispose();
        if (index == _hovered)
            SyncTooltip();
        Invalidate();
    }

    /// <summary>The items that have a cell: those on screen and a row above and below them.</summary>
    public IReadOnlyCollection<int> RealizedIndices => _cells.Keys;

    /// <summary>
    /// Asks each realised cell for its label, detail and glyph again, keeping its thumbnail: for text that changed after
    /// the cells were shown.
    /// </summary>
    public void RefreshText()
    {
        foreach ((int index, Cell cell) in _cells)
        {
            cell.Label = ItemLabel?.Invoke(index) ?? "";
            cell.Detail = ItemDetail?.Invoke(index);
            cell.Glyph = ItemGlyph?.Invoke(index);
            cell.DetailWidth = -1;
        }

        SyncTooltip();
        Invalidate();
    }

    /// <summary>Scrolls an item into view.</summary>
    public void EnsureVisible(int index)
    {
        if (index < 0 || index >= _itemCount)
            return;

        var m = Measure();
        int top = m.RowTop(m.RowOf(index)) - m.Inset;
        int bottom = top + m.Stride + m.Inset;
        int offset = _scroller.Offset;
        int target = offset;
        if (top < offset)
            target = top;
        else if (bottom > offset + m.Box.Height)
            target = Math.Min(top, bottom - m.Box.Height); // an item taller than the view shows its top
        ScrollSnapTo(Math.Clamp(target, 0, m.MaxScroll));
        Invalidate();
    }

    /// <summary>Scrolls to the first item.</summary>
    public void ScrollToTop()
    {
        ScrollSnapTo(0);
        Invalidate();
    }

    /// <summary>How many of the items near the viewport still wait for their thumbnail.</summary>
    public int PendingThumbnails =>
        _cells.Values.Count(cell => cell.Glyph is null && cell.Pixels is null && cell.Failure is null);

    internal Action<Action>? PostForTest { get; set; }
    internal int RealizedCellCountForTest => _cells.Count;
    internal int ScrollOffsetForTest => _scroller.Offset;
    internal int MaxScrollForTest => Measure().MaxScroll;
    internal int ColumnsForTest => Measure().Columns;
    internal int HoveredIndexForTest => _hovered;
    internal Tooltip? ItemTooltipForTest => _tooltip;

    internal byte[]? ThumbnailPixelsForTest(int index) => _cells.TryGetValue(index, out var cell) ? cell.Pixels : null;

    internal void SnapScrollForTest(int offset) => ScrollSnapTo(offset);

    internal Layout.Rectangle ItemRectForTest(int index) => ItemRect(Measure(), index, _scroller.Offset);

    internal void PaintContentForTest(IDrawingContext ctx, Layout.Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    // ── Geometry ──

    /// <summary>
    /// Where the items are. The space before the first row and column and between two items is the same
    /// <see cref="Inset"/>, so a row every <see cref="Stride"/> from the top holds an item and the gap below it.
    /// </summary>
    private readonly record struct Metrics(
        Layout.Rectangle Box,
        int Columns,
        int Side,
        int ItemWidth,
        int ItemHeight,
        int Inset,
        int Rows,
        bool StripReserved
    )
    {
        public int Stride => ItemHeight + Inset;

        public int ContentHeight => Rows == 0 ? 0 : Inset + Rows * Stride;

        public int MaxScroll => Math.Max(0, ContentHeight - Box.Height);

        public Layout.Rectangle Track =>
            new(Box.Right - ScrollbarPainter.StripWidth, Box.Y, ScrollbarPainter.StripWidth, Box.Height);

        public int RowOf(int index) => index / Columns;

        /// <summary>The top of a row's items, from the top of the content.</summary>
        public int RowTop(int row) => Inset + row * Stride;
    }

    private Metrics Measure() => Measure(LocalContentBox());

    private Metrics Measure(Layout.Rectangle box)
    {
        var metrics = MeasureAt(box, box.Width, stripReserved: false);
        return metrics.ContentHeight > box.Height
            ? MeasureAt(box, box.Width - ScrollbarPainter.StripWidth, stripReserved: true)
            : metrics;
    }

    private Metrics MeasureAt(Layout.Rectangle box, int width, bool stripReserved)
    {
        int columns;
        int side;
        int itemWidth;
        int itemHeight;
        int inset;
        if (_view == ThumbnailGridView.List)
        {
            inset = ListInset;
            columns = 1;
            itemHeight = Tokens.Cell;
            side = itemHeight - 2 * ListInset;
            itemWidth = Math.Max(0, width - 2 * inset);
        }
        else
        {
            // A tile keeps one inset around its thumbnail, and a view narrower than the thumbnail shrinks it to fit.
            inset = Tokens.SpacingXs;
            side = Math.Max(1, Math.Min(_thumbnailSize, width - 4 * inset));
            int narrowest = side + 2 * inset;
            columns = Math.Max(1, (width - inset) / (narrowest + inset));
            itemWidth = Math.Max(narrowest, (width - 2 * inset - (columns - 1) * inset) / columns);
            itemHeight = side + Tokens.ListRowHeight + 2 * inset;
        }

        int rows = _itemCount == 0 ? 0 : (_itemCount - 1) / columns + 1;
        return new Metrics(box, columns, side, itemWidth, itemHeight, inset, rows, stripReserved);
    }

    /// <summary>The rows with at least one pixel in view; the last is before the first when there is none.</summary>
    private static (int First, int Last) VisibleRows(in Metrics m, int offset)
    {
        int lastPixel = offset + m.Box.Height - 1 - m.Inset;
        if (m.Rows == 0 || m.Box.Height <= 0 || lastPixel < 0)
            return (0, -1);
        return (Math.Min(m.Rows - 1, offset / m.Stride), Math.Min(m.Rows - 1, lastPixel / m.Stride));
    }

    private static Layout.Rectangle ItemRect(in Metrics m, int index, int offset) =>
        new(
            m.Box.X + m.Inset + index % m.Columns * (m.ItemWidth + m.Inset),
            m.Box.Y + m.RowTop(m.RowOf(index)) - offset,
            m.ItemWidth,
            m.ItemHeight
        );

    /// <summary>The item under a point of the control, or -1: a gap, the scrollbar's strip and the space past the last item hold none.</summary>
    private int IndexAt(in Metrics m, int x, int y)
    {
        var box = m.Box;
        int right = m.StripReserved ? box.Right - ScrollbarPainter.StripWidth : box.Right;
        if (x < box.X || x >= right || y < box.Y || y >= box.Bottom)
            return -1;

        int across = x - box.X - m.Inset;
        int down = y - box.Y - m.Inset + _scroller.Offset;
        if (across < 0 || down < 0)
            return -1;

        int column = across / (m.ItemWidth + m.Inset);
        int row = down / m.Stride;
        if (
            column >= m.Columns
            || across - column * (m.ItemWidth + m.Inset) >= m.ItemWidth
            || down - row * m.Stride >= m.ItemHeight
        )
            return -1;

        long index = (long)row * m.Columns + column;
        return index < _itemCount ? (int)index : -1;
    }

    private static bool InScrollbarStrip(in Metrics m, int x) =>
        m.StripReserved && x >= m.Box.Right - ScrollbarPainter.StripWidth;

    /// <summary>The item whose distance from the top of the view a layout change keeps: the current one if it is in view, else the first visible one.</summary>
    private (int Index, int Top) CaptureAnchor()
    {
        if (_itemCount == 0)
            return (-1, 0);

        var m = Measure();
        int offset = _scroller.Offset;
        var (first, last) = VisibleRows(m, offset);
        int index = Math.Min(_itemCount - 1, first * m.Columns);
        if (_current >= 0 && m.RowOf(_current) >= first && m.RowOf(_current) <= last)
            index = _current;
        return (index, m.RowTop(m.RowOf(index)) - offset);
    }

    private void RestoreAnchor((int Index, int Top) anchor)
    {
        var m = Measure();
        int target = anchor.Index < 0 ? _scroller.Offset : m.RowTop(m.RowOf(anchor.Index)) - anchor.Top;
        ScrollSnapTo(Math.Clamp(target, 0, m.MaxScroll));
    }

    // ── Scrolling ──

    private void ScrollSnapTo(int offset)
    {
        if (offset != _scroller.Offset || _scroller.IsAnimating)
            _scroller.SnapTo(offset);
    }

    private void RefreshHoverSoon()
    {
        _pendingHoverRefresh = true;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
    }

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (_isBusy || horizontal || _scrollbar.IsDragging)
            return false;

        var m = Measure();
        if (m.MaxScroll <= 0)
            return false;

        // One notch moves a row, but never less than a comfortable step nor most of a short view.
        int notch = Math.Max(1, Math.Min(Math.Max(m.Stride, MinWheelNotch), m.Box.Height * 4 / 5));
        if (!_scroller.ScrollByPixels((int)((double)delta / NativeConstants.WHEEL_DELTA * notch), m.MaxScroll))
            return false;

        RefreshHoverSoon();
        Invalidate();
        return true;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        var m = Measure();
        bool animating = _scroller.Tick(deltaMs, m.MaxScroll);
        bool waiting = IssueRequests(m);

        if (_pendingHoverRefresh)
        {
            Invalidate();
            if (!animating)
            {
                _pendingHoverRefresh = false;
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.RefreshHoverAtCursor();
            }
        }

        if (!animating && !waiting)
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        if ((e.Modifiers & KeyModifiers.Ctrl) == 0)
            return false;

        // The list view's rows do not follow the thumbnail size, so there the wheel has nothing to step.
        if (!_isBusy && !e.Horizontal && e.Delta != 0 && _view == ThumbnailGridView.Grid)
            ThumbnailSize = NextStep(_thumbnailSize, larger: e.Delta > 0);
        return true;
    }

    private static int NextStep(int current, bool larger)
    {
        if (larger)
        {
            foreach (int step in SizeSteps)
            {
                if (step > current)
                    return step;
            }

            return current;
        }

        for (int i = SizeSteps.Length - 1; i >= 0; i--)
        {
            if (SizeSteps[i] < current)
                return SizeSteps[i];
        }

        return current;
    }

    // ── Cells and thumbnails ──

    private sealed class Cell : IDisposable
    {
        public string Label { get; set; } = "";
        public string? Detail { get; set; }
        public int DetailWidth { get; set; } = -1;
        public IconKind? Glyph { get; set; }
        public byte[]? Pixels { get; set; }
        public int PixelWidth { get; set; }
        public int PixelHeight { get; set; }

        /// <summary>A frame shown in place of the thumbnail while the item previews on hover (see <c>ShowPreviewFrame</c>).</summary>
        public (byte[] Pixels, int Width, int Height)? Preview { get; set; }
        public string? Failure { get; set; }
        public CancellationTokenSource? Request { get; set; }
        public ThumbnailDelivery? Delivery { get; set; }
        public long RealizedTick { get; set; }
        public bool Requested { get; set; }

        /// <summary>Cancels the request in flight, whose result is then no longer this cell's.</summary>
        public void Dispose()
        {
            Delivery?.Dispose();
            Delivery = null;
            if (Request is not { } request)
                return;
            Request = null;
            request.Cancel();
            request.Dispose();
        }
    }

    private int RequestSize
    {
        get
        {
            foreach (int size in RequestSizes)
            {
                if (size >= _thumbnailSize)
                    return size;
            }

            return RequestSizes[^1];
        }
    }

    /// <summary>Keeps a cell for each item of the visible rows and of one row above and below them, and releases the others.</summary>
    private void RealizeCells(in Metrics m, int firstVisible, int lastVisible)
    {
        int first = 0;
        int last = -1;
        if (lastVisible >= firstVisible)
        {
            first = Math.Max(0, firstVisible - 1) * m.Columns;
            last = (int)Math.Min(_itemCount - 1, (long)(Math.Min(m.Rows - 1, lastVisible + 1) + 1) * m.Columns - 1);
        }

        foreach (int index in _cells.Keys)
        {
            if (index < first || index > last)
                _released.Add(index);
        }
        ReleaseListedCells();

        long now = Now;
        for (int index = first; index <= last; index++)
        {
            if (_cells.ContainsKey(index))
                continue;
            _cells[index] = new Cell
            {
                Label = ItemLabel?.Invoke(index) ?? "",
                Detail = ItemDetail?.Invoke(index),
                Glyph = ItemGlyph?.Invoke(index),
                RealizedTick = now,
            };
        }
    }

    private void ReleaseListedCells()
    {
        foreach (int index in _released)
        {
            if (_cells.Remove(index, out var cell))
                cell.Dispose();
        }
        _released.Clear();
    }

    private void ReleaseAllCells()
    {
        foreach (var cell in _cells.Values)
            cell.Dispose();
        _cells.Clear();
    }

    /// <summary>A changed request size: every realised cell asks again after a new wait, and shows what it has until then.</summary>
    private void ResetRequests()
    {
        long now = Now;
        foreach (var cell in _cells.Values)
        {
            cell.Dispose();
            cell.Requested = false;
            cell.RealizedTick = now;
        }
    }

    /// <summary>
    /// Asks for the thumbnail of each realised cell that has waited long enough, the visible rows first. Returns
    /// whether a cell is still waiting, so the caller keeps the frame tick coming.
    /// </summary>
    private bool IssueRequests(in Metrics m)
    {
        var loader = ThumbnailLoader;
        if (loader is null || _isBusy || _cells.Count == 0)
            return false;

        var (first, last) = VisibleRows(m, _scroller.Offset);
        if (last < first)
            return false;

        long now = Now;
        int size = RequestSize;
        bool waiting = RequestRows(loader, m, first, last, size, now);
        if (first > 0)
            waiting |= RequestRows(loader, m, first - 1, first - 1, size, now);
        if (last < m.Rows - 1)
            waiting |= RequestRows(loader, m, last + 1, last + 1, size, now);
        return waiting;
    }

    private bool RequestRows(
        Func<int, int, CancellationToken, Task<ThumbnailResult>> loader,
        in Metrics m,
        int firstRow,
        int lastRow,
        int size,
        long now
    )
    {
        bool waiting = false;
        int first = firstRow * m.Columns;
        int last = (int)Math.Min(_itemCount - 1, (long)(lastRow + 1) * m.Columns - 1);
        for (int index = first; index <= last; index++)
        {
            if (!_cells.TryGetValue(index, out var cell) || cell.Requested || cell.Glyph is not null)
                continue;
            if (now - cell.RealizedTick < RequestDelayMs)
                waiting = true;
            else
                Request(loader, index, cell, size);
        }

        return waiting;
    }

    private void Request(Func<int, int, CancellationToken, Task<ThumbnailResult>> loader, int index, Cell cell, int size)
    {
        cell.Dispose();
        var request = new CancellationTokenSource();
        cell.Request = request;
        cell.Requested = true;

        Task<ThumbnailResult> task;
        try
        {
            task = loader(index, size, request.Token);
        }
        catch (Exception exception)
        {
            Complete(index, request, null, exception.Message);
            return;
        }

        if (task.IsCompleted)
        {
            Deliver(index, request, task);
            return;
        }

        var delivery = new ThumbnailDelivery(this, index, request, PostForTest ?? MessageLoop.BeginInvoke);
        cell.Delivery = delivery;
        // The holder can release its grid and pixels even when the UI pump never drains the posted callback.
        _ = task.ContinueWith(
            delivery.Receive,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
    }

    private sealed class ThumbnailDelivery(ThumbnailGrid owner, int index, CancellationTokenSource request, Action<Action> post)
        : IDisposable
    {
        private readonly object _gate = new();
        private ThumbnailGrid? _owner = owner;
        private PixelBuffer? _pixels;
        private string? _failure;

        public void Receive(Task<ThumbnailResult> task)
        {
            PixelBuffer? pixels = task.IsCompletedSuccessfully ? task.Result?.Pixels : null;
            string? failure = task.IsCompletedSuccessfully
                ? pixels is null
                    ? task.Result?.FailureReason ?? NoThumbnail
                    : null
                : task.Exception?.GetBaseException().Message ?? RequestCancelled;
            lock (_gate)
            {
                if (_owner is null)
                {
                    pixels?.Dispose();
                    return;
                }
                _pixels = pixels;
                _failure = failure;
            }
            post(Deliver);
        }

        private void Deliver()
        {
            ThumbnailGrid? target;
            PixelBuffer? pixels;
            string? failure;
            lock (_gate)
            {
                target = _owner;
                pixels = _pixels;
                failure = _failure;
                _owner = null;
                _pixels = null;
            }
            target?.Complete(index, request, pixels, failure);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _owner = null;
                _pixels?.Dispose();
                _pixels = null;
                _failure = null;
            }
        }
    }

    private void Deliver(int index, CancellationTokenSource request, Task<ThumbnailResult> task)
    {
        if (!task.IsCompletedSuccessfully)
        {
            Complete(index, request, null, task.Exception?.GetBaseException().Message ?? RequestCancelled);
            return;
        }

        var pixels = task.Result?.Pixels;
        Complete(index, request, pixels, pixels is null ? task.Result?.FailureReason ?? NoThumbnail : null);
    }

    /// <summary>
    /// Gives a request's outcome to its cell. A cell that was released, replaced or asked again holds another request
    /// or none, and the outcome is dropped.
    /// </summary>
    private void Complete(int index, CancellationTokenSource request, PixelBuffer? pixels, string? failure)
    {
        if (!_cells.TryGetValue(index, out var cell) || !ReferenceEquals(cell.Request, request))
        {
            pixels?.Dispose();
            return;
        }

        cell.Request = null;
        cell.Delivery = null;
        request.Dispose();
        if (pixels is not null)
        {
            if (pixels.Format == AssetPreview.Format)
            {
                long bytes = (long)pixels.GetRow(0, 0).Length * pixels.Height;
                if (ThumbnailCacheBytes - (cell.Pixels?.LongLength ?? 0) + bytes <= ThumbnailCacheBudgetBytes)
                {
                    // One array per thumbnail, kept: the drawing context caches its upload by the array's reference.
                    cell.PixelWidth = pixels.Width;
                    cell.PixelHeight = pixels.Height;
                    cell.Pixels = CopyRows(pixels);
                }
                else
                {
                    failure = "Thumbnail cache is full. Increase its memory limit to show more images.";
                }
            }
            else
            {
                failure = WrongFormat;
            }

            pixels.Dispose();
        }

        if (failure is not null)
            cell.Pixels = null;
        cell.Failure = failure;
        if (index == _hovered)
            SyncTooltip();
        Invalidate();
    }

    private static byte[] CopyRows(PixelBuffer pixels)
    {
        int height = pixels.Height;
        int rowBytes = pixels.GetRow(0, 0).Length;
        byte[] rows = new byte[rowBytes * height];
        for (int y = 0; y < height; y++)
            pixels.GetRow(0, y).CopyTo(rows.AsSpan(y * rowBytes, rowBytes));
        return rows;
    }

    // ── Selection ──

    private bool SetCurrent(int index)
    {
        if (_current == index)
            return false;
        _current = index;
        return true;
    }

    private bool SetSelection(int first, int last)
    {
        if (_selection.Ranges.Count == 1 && _selection.Ranges[0] == (first, last))
            return false;
        _selection.Clear();
        _selection.AddRange(first, last);
        return true;
    }

    private void NotifySelection(bool changed)
    {
        if (!changed)
            return;
        Invalidate();
        SelectionChanged?.Invoke();
    }

    private void SelectAlone(int index)
    {
        _anchor = index;
        bool changed = SetSelection(index, index);
        changed |= SetCurrent(index);
        NotifySelection(changed);
    }

    private void SelectRangeTo(int index)
    {
        bool changed = SetSelection(Math.Min(_anchor, index), Math.Max(_anchor, index));
        changed |= SetCurrent(index);
        NotifySelection(changed);
    }

    private void Toggle(int index)
    {
        _anchor = index;
        if (!_selection.Remove(index))
            _selection.Add(index);
        SetCurrent(index);
        NotifySelection(changed: true);
    }

    // ── Pointer ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        var m = Measure();
        if (_scrollbar.IsDragging)
        {
            ScrollSnapTo(Math.Clamp(_scrollbar.DragTo(m.Track, x, y, m.ContentHeight, m.Box.Height), 0, m.MaxScroll));
            Invalidate();
            return;
        }

        // The input router withholds presses and keys from a disabled control, but it still forwards pointer moves.
        bool inert = _isBusy || !Enabled;
        bool barChanged = m.MaxScroll > 0 && !inert ? _scrollbar.UpdateHover(m.Track, x, y) : _scrollbar.ClearHover();
        if (barChanged)
            Invalidate();

        SetHovered(inert || _scrollbar.IsHovered ? -1 : IndexAt(m, x, y));
    }

    protected override void OnDisabled()
    {
        base.OnDisabled();
        if (_scrollbar.ClearHover())
            Invalidate();
        SetHovered(-1);
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_scrollbar.ClearHover())
            Invalidate();
        SetHovered(-1);
    }

    private void SetHovered(int index)
    {
        if (index == _hovered)
            return;
        _hovered = index;
        SyncTooltip();
        Invalidate();
        HoveredChanged?.Invoke(index);
    }

    /// <summary>
    /// Points the one tooltip at the hovered item: its whole name and, when its thumbnail failed, why. Another item
    /// or another text attaches the tooltip again: an open popup never reads its text again, and a click on the grid
    /// cancels the dwell for good. Detaching closes it, and its warm window opens it again at once.
    /// </summary>
    private void SyncTooltip()
    {
        string? text = null;
        if (_hovered >= 0)
        {
            _cells.TryGetValue(_hovered, out var cell);
            string label = cell?.Label ?? ItemLabel?.Invoke(_hovered) ?? "";
            text = cell?.Failure is { } reason ? $"{label}\n{reason}" : label;
        }

        if (string.IsNullOrEmpty(text))
        {
            if (_tooltip is not null)
                _tooltip.Target = null;
            return;
        }

        _tooltip ??= new ItemTooltip();
        if (ReferenceEquals(_tooltip.Target, this) && _tooltipIndex == _hovered && _tooltip.Text == text)
            return;

        _tooltipIndex = _hovered;
        _tooltip.Text = text;
        _tooltip.Target = this;
        _tooltip.BeginHover(); // attached under the pointer: its MouseEntered has already passed
    }

    /// <summary>
    /// Closes without the leave fade. A tooltip opened again while its window fades out reuses that window, which
    /// keeps the previous item's size and place.
    /// </summary>
    private sealed class ItemTooltip : Tooltip
    {
        protected override bool AnimateTransitions => false;
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        _suppressClick = false;
        base.OnMouseDown(button, x, y);
        if (_isBusy)
            return;

        var m = Measure();
        if (button == MouseButton.Right)
        {
            if (InScrollbarStrip(m, x))
                return;

            // A right-click targets what it lands on: an unselected item becomes the selection, and an item of the
            // selected group keeps the group for the menu to act on.
            int index = IndexAt(m, x, y);
            if (index >= 0 && !_selection.Contains(index))
                SelectAlone(index);
            ShowContextMenu(index);
            return;
        }

        if (button != MouseButton.Left)
            return;

        if (_scrollbar.BeginDrag(m.Track, x, y, _scroller.Offset, m.ContentHeight, m.Box.Height) is int offset)
        {
            ScrollSnapTo(Math.Clamp(offset, 0, m.MaxScroll));
            _suppressClick = true;
            if (_scrollbar.IsDragging) // a stepper click starts no drag, and a capture would never be released
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button == MouseButton.Left && _scrollbar.IsDragging)
        {
            EndScrollbarDrag();
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
        }
    }

    protected internal override void OnMouseCaptureLost()
    {
        base.OnMouseCaptureLost();
        EndScrollbarDrag();
    }

    private void EndScrollbarDrag()
    {
        if (!_scrollbar.IsDragging)
            return;
        _scrollbar.EndDrag();
        Invalidate();
    }

    private void ShowContextMenu(int index)
    {
        ItemRightClicked?.Invoke(index);

        var menu = ItemContextMenu?.Invoke(index);
        if (menu is { Items.Count: > 0 } && (OwnerWindow ?? FindOwnerWindow())?.Handle is { } host && host != IntPtr.Zero)
        {
            InputState.GetCursorPos(out var point);
            menu.Show(host, point.X, point.Y, this);
        }
    }

    protected internal override void OnClick() => ClickItem(IsKeyDown(VkControl), IsKeyDown(VkShift));

    /// <summary>The click path with its Ctrl and Shift state supplied, so a test does not read the machine's key state.</summary>
    internal void ClickItem(bool ctrl, bool shift)
    {
        if (_suppressClick)
        {
            _suppressClick = false;
            return;
        }

        if (_isBusy)
            return;

        base.OnClick();

        int index = _hovered;
        if (index < 0 || index >= _itemCount)
            return;

        long now = Now;
        bool doubleClick = index == _lastClickIndex && now - _lastClickTick <= NativeMethods.GetDoubleClickTime();
        _lastClickTick = now;
        _lastClickIndex = index;

        bool multiple = SelectionMode == ListSelectionMode.Multiple;
        if (multiple && shift && _anchor >= 0)
            SelectRangeTo(index);
        else if (multiple && ctrl)
            Toggle(index);
        else
            SelectAlone(index);

        if (doubleClick)
        {
            _lastClickTick = 0;
            _lastClickIndex = -1;
            ItemActivated?.Invoke(index);
        }
    }

    // ── Keyboard ──

    private static bool IsKeyDown(int virtualKey) => InputState.IsKeyDown(virtualKey);

    protected internal override bool OnKeyDown(int keyCode) => OnKeyDown(keyCode, IsKeyDown(VkControl), IsKeyDown(VkShift));

    internal bool OnKeyDown(int keyCode, bool ctrl, bool shift)
    {
        bool handled = HandleKey(keyCode, ctrl, shift);
        // Keys move the current item, so it becomes the keyboard's and its outline shows (TreeView does the same).
        if (handled)
            IsFocusVisible = true;
        return handled;
    }

    private bool HandleKey(int keyCode, bool ctrl, bool shift)
    {
        if (_isBusy || _itemCount == 0)
            return false;

        bool multiple = SelectionMode == ListSelectionMode.Multiple;
        switch (keyCode)
        {
            case VkA when ctrl && multiple:
                SelectAll();
                return true;
            case VkReturn when _current >= 0:
                ItemActivated?.Invoke(_current);
                return true;
            case VkSpace when multiple && _current >= 0:
                Toggle(_current);
                return true;
        }

        int target = NavigationTarget(keyCode);
        if (target < 0)
            return false;

        if (multiple && shift)
        {
            if (_anchor < 0)
                _anchor = _current >= 0 ? _current : target;
            SelectRangeTo(target);
        }
        else if (multiple && ctrl)
        {
            NotifySelection(SetCurrent(target));
        }
        else
        {
            SelectAlone(target);
        }

        EnsureVisible(target);
        return true;
    }

    /// <summary>Where a navigation key takes the current item, or -1 for a key the view does not navigate with.</summary>
    private int NavigationTarget(int keyCode)
    {
        bool navigates = keyCode is VkUp or VkDown or VkHome or VkEnd or VkPageUp or VkPageDown;
        if (!navigates && (_view == ThumbnailGridView.List || keyCode is not (VkLeft or VkRight)))
            return -1;

        int last = _itemCount - 1;
        if (keyCode == VkEnd)
            return last;
        if (keyCode == VkHome || _current < 0)
            return 0;

        var m = Measure();
        int columns = m.Columns;
        long page = (long)Math.Max(1, m.Box.Height / m.Stride) * columns;
        return keyCode switch
        {
            VkLeft => Math.Max(0, _current - 1),
            VkRight => Math.Min(last, _current + 1),
            VkUp => _current >= columns ? _current - columns : _current,
            // With no item straight below, the last item is the way into a lower row.
            VkDown => _current + columns <= last ? _current + columns
            : m.RowOf(_current) < m.RowOf(last) ? last
            : _current,
            VkPageUp => (int)Math.Max(0, _current - page),
            _ => (int)Math.Min(last, _current + page),
        };
    }

    // ── Box and paint ──

    protected override BoxStyle ComputeBoxStyle()
    {
        var border = ShowBorder ? (IsFocusVisible ? Tokens.BorderFocus : Tokens.Border) : (Color?)null;
        return new BoxStyle
        {
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            Radius = new CornerRadius(ShowBorder ? Tokens.RadiusLg : 0),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // Fills, images and the scrollbar stay inside the border's rounded corners.
        float innerRadius = ShowBorder ? Math.Max(Tokens.RadiusLg - 1f, 0f) : 0f;
        var state = ctx.SaveState();
        ctx.SetClipRoundedRect(
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            new CornerRadius(innerRadius)
        );

        if (_isBusy)
            PaintSkeleton(ctx, contentArea);
        else if (_itemCount == 0)
            PaintEmpty(ctx, contentArea);
        else
            PaintItems(ctx, contentArea);

        ctx.RestoreState(state);
    }

    private void PaintItems(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var m = Measure(contentArea);
        _scroller.ClampTo(m.MaxScroll);
        int offset = _scroller.Offset;
        var (first, last) = VisibleRows(m, offset);

        RealizeCells(m, first, last);
        if (IssueRequests(m))
            (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);

        bool list = _view == ThumbnailGridView.List;
        Color hover = Tokens.HoverStepFor(HostSurface);
        bool outlineCurrent = IsFocusVisible;
        for (int row = first; row <= last; row++)
        {
            for (int column = 0; column < m.Columns; column++)
            {
                long at = (long)row * m.Columns + column;
                if (at >= _itemCount)
                    break;

                int index = (int)at;
                var rect = ItemRect(m, index, offset);
                var cell = _cells[index];
                if (index == _hovered)
                    ctx.FillRoundedRect(rect.X, rect.Y, rect.Width, rect.Height, Tokens.RadiusSm, hover);
                if (_selection.Contains(index))
                    ctx.FillRoundedRect(rect.X, rect.Y, rect.Width, rect.Height, Tokens.RadiusSm, Tokens.SelectionFill);

                if (list)
                    PaintRow(ctx, m, cell, rect);
                else
                    PaintTile(ctx, m, cell, rect);

                if (outlineCurrent && index == _current)
                {
                    ctx.DrawRoundedRect(
                        rect.X + 0.5f,
                        rect.Y + 0.5f,
                        rect.Width - 1,
                        rect.Height - 1,
                        Tokens.RadiusSm,
                        Tokens.BorderFocus,
                        1f
                    );
                }
            }
        }

        if (m.MaxScroll > 0)
        {
            _scrollbar.Paint(ctx, m.Track, offset, m.ContentHeight, m.Box.Height, Tokens);
            if (_scrollbar.IsAnimating || _scroller.IsAnimating)
                Invalidate();
        }
    }

    private static void PaintTile(IDrawingContext ctx, in Metrics m, Cell cell, Layout.Rectangle tile)
    {
        int wellX = tile.X + (tile.Width - m.Side) / 2;
        int wellY = tile.Y + m.Inset;
        ctx.FillRoundedRect(wellX, wellY, m.Side, m.Side, Tokens.RadiusSm, Tokens.Surface2);
        PaintThumbnail(ctx, cell, wellX, wellY, m.Side);

        ThemeRenderer.DrawText(
            ctx,
            cell.Label,
            Tokens.Foreground,
            tile.X + m.Inset,
            wellY + m.Side,
            tile.Width - 2 * m.Inset,
            Tokens.ListRowHeight,
            Tokens.FontSizeSm,
            Tokens.FontWeightNormal,
            hAlign: 1,
            vAlign: 1,
            trim: true
        );
    }

    private static void PaintRow(IDrawingContext ctx, in Metrics m, Cell cell, Layout.Rectangle row)
    {
        int wellX = row.X + Tokens.SpacingSm;
        int wellY = row.Y + ListInset;
        ctx.FillRoundedRect(wellX, wellY, m.Side, m.Side, Tokens.RadiusSm, Tokens.Surface2);
        PaintThumbnail(ctx, cell, wellX, wellY, m.Side);

        int textX = wellX + m.Side + Tokens.SpacingSm;
        int textEnd = row.Right - Tokens.SpacingSm;
        int nameWidth = Math.Max(0, textEnd - textX);
        if (cell.Detail is { Length: > 0 } detail)
        {
            if (cell.DetailWidth < 0)
            {
                float measured = ThemeRenderer.MeasureText(ctx, detail, Tokens.FontSizeSm, Tokens.FontWeightNormal).Width;
                cell.DetailWidth = (int)MathF.Ceiling(measured);
            }

            // The detail never takes more than half the row from the name.
            int detailWidth = Math.Min(cell.DetailWidth, nameWidth / 2);
            ThemeRenderer.DrawText(
                ctx,
                detail,
                Tokens.ForegroundMuted,
                textEnd - detailWidth,
                row.Y,
                detailWidth,
                row.Height,
                Tokens.FontSizeSm,
                Tokens.FontWeightNormal,
                hAlign: 2,
                vAlign: 1,
                trim: true
            );
            nameWidth = Math.Max(0, nameWidth - detailWidth - Tokens.SpacingSm);
        }

        ThemeRenderer.DrawText(
            ctx,
            cell.Label,
            Tokens.Foreground,
            textX,
            row.Y,
            nameWidth,
            row.Height,
            Tokens.FontSizeMd,
            Tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1,
            trim: true
        );
    }

    /// <summary>
    /// The item's own glyph, or the image fitted in its well and never scaled up, or the glyph of a failed load; a
    /// pending cell shows the well alone.
    /// </summary>
    private static void PaintThumbnail(IDrawingContext ctx, Cell cell, int wellX, int wellY, int side)
    {
        if (cell.Glyph is { } own)
        {
            PaintGlyph(ctx, own, wellX, wellY, side);
        }
        else if ((cell.Preview?.Pixels ?? cell.Pixels) is { } pixels)
        {
            int pixelWidth = cell.Preview?.Width ?? cell.PixelWidth;
            int pixelHeight = cell.Preview?.Height ?? cell.PixelHeight;
            float width = pixelWidth;
            float height = pixelHeight;
            if (pixelWidth > side || pixelHeight > side)
            {
                // The longer side takes the well's side exactly, and the other keeps at least a pixel.
                bool wide = pixelWidth >= pixelHeight;
                width = wide ? side : Math.Max(1f, (float)pixelWidth * side / pixelHeight);
                height = wide ? Math.Max(1f, (float)pixelHeight * side / pixelWidth) : side;
            }

            ctx.DrawImageData(
                pixels,
                pixelWidth,
                pixelHeight,
                wellX + (side - width) / 2f,
                wellY + (side - height) / 2f,
                width,
                height,
                BitmapInterpolation.Linear
            );
        }
        else if (cell.Failure is not null)
        {
            PaintGlyph(ctx, IconKind.ImageOff, wellX, wellY, side);
        }
    }

    private static void PaintGlyph(IDrawingContext ctx, IconKind kind, int wellX, int wellY, int side)
    {
        float glyph = Math.Min(side, Math.Clamp(side / 2f, MinGlyphSide, MaxGlyphSide));
        IconPainter.Stroke(ctx, kind, wellX + (side - glyph) / 2f, wellY + (side - glyph) / 2f, glyph, Tokens.ForegroundMuted);
    }

    private void PaintEmpty(IDrawingContext ctx, Layout.Rectangle box)
    {
        if (string.IsNullOrEmpty(_emptyText))
            return;

        ThemeRenderer.DrawText(
            ctx,
            _emptyText,
            Tokens.ForegroundMuted,
            box.X,
            box.Y,
            box.Width,
            box.Height,
            Tokens.FontSizeMd,
            Tokens.FontWeightNormal,
            hAlign: 1,
            vAlign: 1,
            wordWrap: true
        );
    }

    /// <summary>
    /// Static placeholders where the first items would be, whatever the item count: the host may not know it yet. No
    /// strip is reserved, since nothing scrolls while busy.
    /// </summary>
    private void PaintSkeleton(IDrawingContext ctx, Layout.Rectangle box)
    {
        var m = MeasureAt(box, box.Width, stripReserved: false);
        bool list = _view == ThumbnailGridView.List;
        float barHeight = Tokens.FontSizeSm; // a bar stands in for one line of text
        int rows = Math.Max(1, box.Height / m.Stride);
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < m.Columns; column++)
            {
                var item = ItemRect(m, row * m.Columns + column, 0);
                if (list)
                {
                    int wellX = item.X + Tokens.SpacingSm;
                    int textX = wellX + m.Side + Tokens.SpacingSm;
                    ctx.FillRoundedRect(wellX, item.Y + ListInset, m.Side, m.Side, Tokens.RadiusSm, Tokens.Surface3);
                    ctx.FillRoundedRect(
                        textX,
                        item.Y + (item.Height - barHeight) / 2f,
                        Math.Max(0, (item.Right - Tokens.SpacingSm - textX) / 2),
                        barHeight,
                        Tokens.RadiusSm,
                        Tokens.Surface3
                    );
                }
                else
                {
                    int wellX = item.X + (item.Width - m.Side) / 2;
                    int wellY = item.Y + m.Inset;
                    ctx.FillRoundedRect(wellX, wellY, m.Side, m.Side, Tokens.RadiusSm, Tokens.Surface3);
                    ctx.FillRoundedRect(
                        wellX + m.Side / 4,
                        wellY + m.Side + (Tokens.ListRowHeight - barHeight) / 2f,
                        m.Side / 2,
                        barHeight,
                        Tokens.RadiusSm,
                        Tokens.Surface3
                    );
                }
            }
        }
    }

    // ── Focus, layout, theme ──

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

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // Another width is another column count, so the offset alone would land on other items.
        bool resized = bounds.Width != Width || bounds.Height != Height;
        var anchor = resized ? CaptureAnchor() : default;
        base.ArrangeOverride(bounds);
        if (resized)
            RestoreAnchor(anchor);
    }

    public override Size MeasureOverride(Size available) =>
        new(
            HasExplicitWidth ? AuthoredWidth : Math.Min(DefaultWidth, available.Width),
            HasExplicitHeight ? AuthoredHeight : Math.Min(DefaultHeight, available.Height)
        );

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
        foreach (var cell in _cells.Values)
            cell.DetailWidth = -1; // measured in the old theme's font
        Invalidate();
    }

    protected override void OnDisposing()
    {
        base.OnDisposing();
        ReleaseAllCells();
        _tooltip?.Dispose();
        _tooltip = null;
    }
}
