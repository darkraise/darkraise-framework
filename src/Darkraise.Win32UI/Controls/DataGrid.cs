namespace Darkraise.Win32UI.Controls;

using System.Collections;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Text;
using Darkraise.Win32UI.Theming;

public partial class DataGrid : Control, IScrollable, IFrameTickable, IAutomationFragmentSource
{
    internal override bool AllowsPaintCulling => false;

    public DataGrid()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    private IList? _itemsSource;
    private int _selectedIndex = -1;
    private int _hoveredRow = -1;
    private int _hoverCol = -1;
    private Tooltip? _cellTooltip;
    private bool[] _headerTrimmed = [];
    private int _headerHoverCol = -1;
    private int _headerPressCol = -1; // default-text header cell held down on the sort press (D-6)
    private int _headerFocusCol = -1; // keyboard focus parked in the header row via Ctrl+Up (D-7)
    private int _hoverX;
    private int _hoverY;
    private readonly SmoothScroller _scroller = new();
    private bool _cursorIsHand;
    private int[]? _sortedIndices;
    private readonly ScrollbarPainter _scrollbar = new();
    private Layout.Rectangle _scrollbarTrack;

    // Sort indicator animation: rotation 0=asc / 180=desc plus an opacity fade.
    // Single active icon — switching the sorted column pops the old indicator and
    // fades the new one in (no cross-fade, by design). _sortColumn owns the slot
    // for the whole opacity animation (fade-in through fade-out); the header text
    // slot stays reserved that entire span so the text does not reflow as it fades.
    private int _sortColumn = -1;
    private readonly AngleTween _sortAngle = new();
    private float _sortOpacity;
    private float _sortOpacityTarget;
    private bool _sortStateInitialized;

    // data.md:25: "Cell padding SpacingMd horizontal" — the density-driven default; CellPadding
    // overrides it when set. Instance (not static) because it now depends on CellPadding.
    private int CellPaddingH => CellPadding ?? Tokens.SpacingMd;

    // HeaderPadding falls back to the effective cell padding, so a header stays visually aligned
    // with the body cells unless it's given its own override.
    private int HeaderPaddingH => HeaderPadding ?? CellPaddingH;
    private const float SortIconSize = 14f;

    /// <summary>
    /// Horizontal inset applied to every body cell — the hosted-control render/hit-test rect
    /// (<see cref="CellContentRect"/>) and the default cell text. <see langword="null"/> (the
    /// default) tracks the theme density via <c>Tokens.SpacingMd</c>; setting it overrides the
    /// density value for every cell.
    /// </summary>
    public int? CellPadding { get; set; }

    /// <summary>
    /// Horizontal inset applied to a header cell whose content fills it (the default, left-aligned
    /// <see cref="DataGridColumn.HeaderContent"/>). <see langword="null"/> (the default) falls back
    /// to <see cref="CellPadding"/>, then to the theme density — so an unset header lines up with
    /// the body cells. Setting it overrides both for the header row only.
    /// </summary>
    public int? HeaderPadding { get; set; }

    /// <summary>
    /// The cell rectangle inset by <see cref="CellPaddingH"/> on both sides — the single source
    /// consumed by the hosted-cell render call (in <see cref="DrawRows"/>), <see cref="CellControlHit"/>,
    /// and <see cref="CellControlLocal"/>, so a click always resolves to exactly where the control
    /// was drawn (render and hit-test cannot drift apart).
    /// </summary>
    private Layout.Rectangle CellContentRect(int x, int y, int w, int h)
    {
        int pad = CellPaddingH;
        return new Layout.Rectangle(x + pad, y, Math.Max(0, w - pad * 2), h);
    }

    public List<DataGridColumn> Columns { get; } = [];

    public IList? ItemsSource
    {
        get => _itemsSource;
        set
        {
            CancelEditForLifecycle();
            ClearCellControls(); // realized cell controls are keyed to the old source items
            _focusRow = _focusCol = -1;
            _headerFocusCol = -1;
            _itemsSource = value;
            _selectedIndex = -1;
            ClearSelectionSets();
            _checkedRows.Clear(); // the checked set is independent of row selection but still keyed to source indices
            _hoveredRow = -1;
            _hoverCol = -1;
            // A cursor resting on a cell would otherwise keep the old item's text pending on the shared tooltip.
            ShowSharedTooltip(null);
            _dropHighlightIndex = -1; // keyed to a source index, like the selection above
            _scroller.SnapTo(0);
            _pendingScroll = -1; // a row index asked for under the old source names nothing in the new one
            _pendingOffset = -1;
            _sortedIndices = null;
            Invalidate();
        }
    }

    /// <summary>Give this grid keyboard focus.</summary>
    public void Focus() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: true);

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int count = _itemsSource?.Count ?? 0;
            var clamped = value < 0 || value >= count ? -1 : value;
            // Setting SelectedIndex collapses any multi-selection to a single selected row.
            if (_selectedIndex == clamped && _selectedRows.Count <= 1 && (clamped < 0 || _selectedRows.Contains(clamped)))
                return;
            _selectedIndex = clamped;
            ClearSelectionSets();
            if (clamped >= 0)
            {
                _selectedRows.Add(clamped);
                // Focus the selected row so its selection outline (OnPaintForeground) renders, like a click.
                SetFocusedCell(DisplayRowForSource(clamped), _focusCol >= 0 ? _focusCol : 0);
            }
            else
            {
                _focusRow = _focusCol = -1;
            }
            Invalidate();
            SelectionChanged?.Invoke(_selectedIndex);
        }
    }

    public object? SelectedItem =>
        _selectedIndex >= 0 && _itemsSource is not null && _selectedIndex < _itemsSource.Count
            ? _itemsSource[_selectedIndex]
            : null;

    public int RowHeight { get; set; } = 36;
    public int HeaderHeight { get; set; } = 36;
    public bool IsSortable { get; set; } = true;

    /// <summary>
    /// When true, the data area holds a whole number of rows (the remainder stays empty below the last one) and a
    /// wheel step or a scrollbar drag comes to rest on a row boundary, so no row is ever shown cut at the top.
    /// </summary>
    public bool WholeRowScroll { get; set; }

    /// <summary>
    /// The width the columns need at least: fixed widths and every <see cref="DataGridColumn.MinHeaderChars"/>
    /// and <see cref="DataGridColumn.MinWidth"/> floor, with <see cref="DataGridColumn.Flex"/> columns at their floors. Wider than the grid, it is the width
    /// <see cref="MeasureOverride"/> asks for, so a horizontal <c>ScrollViewer</c> host can scroll the grid sideways.
    /// </summary>
    public int ColumnsExtent
    {
        get
        {
            int total = 0;
            for (int i = 0; i < Columns.Count; i++)
                total += Columns[i].Flex > 0 ? ColumnFloor(Columns[i]) : Math.Max(Columns[i].Width, ColumnFloor(Columns[i]));
            return total;
        }
    }

    /// <summary>
    /// When false, a header click or <see cref="SortBy(int, SortDirection?)"/> moves the arrow and
    /// raises <see cref="SortChanged"/> but leaves the <see cref="ItemsSource"/> order alone, for a
    /// consumer that sorts at its source, such as a paged query.
    /// </summary>
    public bool SortsItems { get; set; } = true;

    private bool _isReadOnly;

    /// <summary>
    /// When true, the entire grid is read-only: no cell enters edit mode regardless of any
    /// column's <see cref="DataGridColumn.IsReadOnly"/>. Selection, sorting, and scrolling are
    /// unaffected. Defaults to false. Setting it true closes any open editor or dropdown.
    /// </summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly == value)
                return;
            _isReadOnly = value;
            if (value)
                CancelEditForLifecycle();
            Invalidate();
        }
    }

    private bool _isBusy;
    private float _skeletonPulse;

    /// <summary>
    /// data.md DataGrid Busy row: the header stays, the body swaps to skeleton rows — per-column
    /// <c>Surface2</c> bars with the Skeleton pulse (static under reduced motion) — the footprint
    /// is preserved, and input (selection keys, row clicks, wheel scroll) is ignored while the
    /// data loads. Any open cell editor closes. <see cref="Control.Enabled"/> is untouched.
    /// </summary>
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
                CancelEditForLifecycle(); // an editor over skeleton rows is meaningless
                if (MotionSettings.AnimationsEnabled)
                    (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
            }
            // Not busy: OnFrameTick's aggregate-settle check drops the registration once the
            // pulse (and any other live animation) stops reporting activity.
            Invalidate();
        }
    }

    public event Action<int>? SelectionChanged;
    public event Action<DataGridColumn, SortDirection?>? SortChanged;

    /// <summary>
    /// Raised on a right-click over a data row. The row under the cursor is selected first, then its
    /// index is passed so a host can show a context menu (-1 when the click misses every row).
    /// </summary>
    public event Action<int>? RowRightClicked;

    /// <summary>
    /// A single left press on a body row, with the row's source index, after the selection moved. Not
    /// raised for the header, the scrollbar, a checkbox glyph, a combo cell, a hosted cell control that
    /// takes the press, or a press inside an open editor.
    /// </summary>
    public event Action<int>? RowClicked;

    /// <summary>
    /// The second press of a left double click on the same body cell, with the row's source index. Same
    /// exclusions as <see cref="RowClicked"/>. Raised last, after any edit the double click begins, so a
    /// handler may tear the grid down.
    /// </summary>
    public event Action<int>? RowDoubleClicked;

    /// <summary>
    /// Raised before a cell edit is written. Set <see cref="DataGridCellEditEventArgs.Cancel"/>
    /// to veto the commit and keep the editor open.
    /// </summary>
    public event EventHandler<DataGridCellEditEventArgs>? CellEditCommitting;

    /// <summary>Raised after a cell edit has been written to the source item.</summary>
    public event EventHandler<DataGridCellEditEventArgs>? CellEdited;

    protected override string GetWindowClassName() => "DarkraiseDataGrid";

    // ── Scroll metrics ──

    private int BorderWidth => (int)CurrentBoxStyle.BorderWidth;
    private int ContentWidth => Width - BorderWidth * 2;
    private int ContentHeight => (_itemsSource?.Count ?? 0) * RowHeight;
    private int DataAreaHeight
    {
        get
        {
            int height = Height - HeaderHeight - BorderWidth * 2;
            return WholeRowScroll && RowHeight > 0 && height > RowHeight ? height - height % RowHeight : height;
        }
    }

    private int RestOffset(int offset) =>
        WholeRowScroll && RowHeight > 0 ? (int)Math.Round(offset / (double)RowHeight) * RowHeight : offset;

    private int MaxScroll => Math.Max(0, ContentHeight - DataAreaHeight);

    // ── IScrollable ──

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (_isBusy || horizontal || MaxScroll <= 0 || _scrollbar.IsDragging)
            return false;

        // A wheel gesture while editing moves the cell out from under the editor, so discard
        // the edit on any wheel input once the grid is scrollable (even an at-edge no-op).
        CancelEditForLifecycle();

        // Scaled in floating point, not integer-divided: a sub-detent delta (every precision
        // touchpad sends them) would floor to a zero-pixel step, and a zero step makes HandleScroll
        // report the wheel unconsumed, so the Window routes past this control instead of scrolling it.
        int scrollAmount = (int)((double)delta / NativeConstants.WHEEL_DELTA * 3 * 20);
        bool moved =
            WholeRowScroll && RowHeight > 0
                ? _scroller.ScrollByLines(WheelRows(scrollAmount), RowHeight, MaxScroll)
                : _scroller.ScrollByPixels(scrollAmount, MaxScroll);
        if (!moved)
            return false;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        Invalidate();
        return true;
    }

    // The pixel step in whole rows, at least one, so a sub-detent delta still moves the grid.
    private int WheelRows(int scrollAmount) =>
        Math.Sign(scrollAmount) * Math.Max(1, (int)Math.Round(Math.Abs(scrollAmount) / (double)RowHeight));

    // ── Box Model ──

    // D-27 (data.md): the frame is 1px Border at RadiusLg; focus is expressed ONLY by the §6
    // keyboard ring — a mouse click must not recolor the whole frame.
    protected override BoxStyle ComputeBoxStyle() =>
        new BoxStyle
        {
            Background = Tokens.SurfaceBase,
            BorderColor = Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusLg),
            ClipChildren = true,
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (_pendingOffset >= 0 && Height > 0 && DataAreaHeight > 0)
        {
            _scroller.SnapTo(Math.Clamp(_pendingOffset, 0, MaxScroll));
            _pendingOffset = -1;
        }
        if (_pendingScroll >= 0 && Height > 0 && DataAreaHeight > 0)
        {
            int pending = _pendingScroll;
            _pendingScroll = -1;
            EnsureVisible(pending);
        }
        EnsureSortStateInitialized();
        EnsureSelectionColumn();
        _scroller.ClampTo(MaxScroll);
        var w = contentArea.Width;
        var h = contentArea.Height;
        int reserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
        var colWidths = CalculateColumnWidths(w - reserve);
        foreach (var column in Columns)
            column.PaintedIn = this; // Columns is a plain list, so a column learns of its grid here

        // Clip painted content (rows, hover/selected fills, scrollbar) to the inner
        // rounded rect so it can't square off the control's rounded corners. This clip spans the
        // whole content area, so all four of its corners are the frame's — hence a uniform radius.
        float innerRadius = Math.Max(Tokens.RadiusLg - BorderWidth, 0);
        var clipState = ctx.SaveState();
        ctx.SetClipRoundedRect(contentArea.X, contentArea.Y, w, h, new CornerRadius(innerRadius));

        DrawHeader(ctx, colWidths, w, contentArea.X, contentArea.Y, innerRadius);
        if (_isBusy)
            DrawSkeletonRows(ctx, colWidths, contentArea.X, contentArea.Y);
        else
            DrawRows(ctx, colWidths, w - reserve, h, contentArea.X, contentArea.Y);

        ctx.RestoreState(clipState);
        NotifyRealisedRows();
    }

    // data.md Busy row: per-column Surface2 bars in every viewport row, pulsing on the Skeleton
    // control's exact curve (opacity 1.0 → 0.5 → 1.0; frozen at 0.8 under reduced motion).
    private void DrawSkeletonRows(IDrawingContext ctx, int[] colWidths, int originX, int originY)
    {
        // Paint-time re-arm (Skeleton's pattern): covers late attach and reduced-motion flips.
        if (MotionSettings.AnimationsEnabled)
            (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);

        float alpha = MotionSettings.AnimationsEnabled ? 0.75f + 0.25f * MathF.Cos(_skeletonPulse * MathF.PI * 2f) : 0.8f;
        var barColor = Tokens.Surface2.WithAlpha((byte)(Tokens.Surface2.A * alpha));

        int dataAreaTop = originY + HeaderHeight;
        int rows = Math.Max(1, DataAreaHeight / RowHeight);
        for (int i = 0; i < rows; i++)
        {
            int rowY = dataAreaTop + i * RowHeight;
            int x = originX;
            for (int c = 0; c < colWidths.Length; c++)
            {
                float barH = Tokens.FontSizeSm; // a bar stands in for one line of cell text
                float barW = Math.Max(0, colWidths[c] - CellPaddingH * 2);
                if (barW > 0)
                    ctx.FillRoundedRect(x + CellPaddingH, rowY + (RowHeight - barH) / 2f, barW, barH, Tokens.RadiusSm, barColor);
                x += colWidths[c];
            }
        }
    }

    internal void PaintContentForTest(IDrawingContext ctx, Layout.Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    internal void RouteLeftClickForTest(int x, int y) => OnMouseDown(MouseButton.Left, x, y);

    internal void RouteMouseMoveForTest(int x, int y) => OnMouseMove(x, y);

    /// <summary>
    /// Sort programmatically by a column reference. Prefer this over the index overload when
    /// <see cref="ShowSelectionColumn"/> is on — the grid-managed checkbox column is inserted at
    /// <c>Columns[0]</c> and shifts every declared column's index by one.
    /// </summary>
    public void SortBy(DataGridColumn column, SortDirection? direction)
    {
        ArgumentNullException.ThrowIfNull(column);
        int index = Columns.IndexOf(column);
        if (index < 0)
            throw new ArgumentException("The column does not belong to this grid.", nameof(column));
        SortBy(index, direction);
    }

    /// <summary>
    /// Sort programmatically by the given column (index into <see cref="Columns"/>), or clear the
    /// sort with a null <paramref name="direction"/>. Runs the same indicator animation and
    /// <see cref="ApplySort"/>/<see cref="SortChanged"/> path as a header click. Note that
    /// assigning <see cref="ItemsSource"/> drops the sorted order, so a consumer keeping a
    /// default sort re-applies it after each reassignment.
    /// </summary>
    public void SortBy(int columnIndex, SortDirection? direction)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(columnIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(columnIndex, Columns.Count);

        var column = Columns[columnIndex];
        foreach (var c in Columns)
        {
            if (c != column)
                c.SortDirection = null;
        }

        CancelEditForLifecycle();
        column.SortDirection = direction;
        BeginSortAnimation(columnIndex, direction);
        ApplySort(column, direction);
        Invalidate();
        SortChanged?.Invoke(column, direction);
    }

    /// <summary>
    /// Sets the header sort INDICATOR (the arrow) to reflect a sort the consumer has ALREADY applied to
    /// its data, WITHOUT re-sorting or raising <see cref="SortChanged"/>. Use at init when the bound data
    /// is pre-sorted: calling <see cref="SortBy(DataGridColumn, SortDirection?)"/> there would reorder the
    /// rows and fire the event, looping a consumer that re-sorts on <see cref="SortChanged"/>. A later
    /// header click cycles from this state as usual.
    /// </summary>
    public void SetSortIndicator(DataGridColumn column, SortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(column);
        int index = Columns.IndexOf(column);
        if (index < 0)
            throw new ArgumentException("The column does not belong to this grid.", nameof(column));
        SetSortIndicator(index, direction);
    }

    /// <summary>Index overload of <see cref="SetSortIndicator(DataGridColumn, SortDirection)"/>.</summary>
    public void SetSortIndicator(int columnIndex, SortDirection direction)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(columnIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(columnIndex, Columns.Count);

        var column = Columns[columnIndex];
        foreach (var c in Columns)
        {
            if (c != column)
                c.SortDirection = null;
        }
        column.SortDirection = direction;

        // Establish the icon's visual state directly (as EnsureSortStateInitialized does for a pre-set
        // SortDirection) — snap the angle, show it at full opacity, no fade — but never touch the data or
        // raise SortChanged. Mark init done so the first-paint scan does not re-run over this.
        _sortColumn = columnIndex;
        _sortStateInitialized = true;
        _sortAngle.Snap(direction == SortDirection.Ascending ? 0f : 180f);
        _sortOpacity = 1f;
        _sortOpacityTarget = 1f;
        Invalidate();
    }

    internal void SortColumnForTest(int columnIndex, SortDirection? direction) => SortBy(columnIndex, direction);

    internal void TickSortForTest(float deltaMs) => ((IFrameTickable)this).OnFrameTick(deltaMs);

    internal float SortIconAngleForTest => _sortAngle.Current;
    internal float SortIconOpacityForTest => _sortOpacity;
    internal int SortColumnIndexForTest => _sortColumn;
    internal bool IsSortAnimatingForTest => _sortAngle.IsAnimating || MathF.Abs(_sortOpacity - _sortOpacityTarget) > 0.01f;
    internal int ScrollOffsetForTest => _scroller.Offset;
    internal bool IsScrollAnimatingForTest => _scroller.IsAnimating;

    internal int SourceIndexForTest(int displayRow) => SourceIndex(displayRow);

    private void DrawHeader(IDrawingContext ctx, int[] colWidths, int totalWidth, int originX, int originY, float innerRadius)
    {
        SyncHeaderControls();
        // data.md header rest: the band is SurfaceHeader — the chrome role fill the hover/press
        // steps below step above (a Surface2 band would sit ABOVE its own Surface1 hover).
        ctx.FillRoundedRectTopBottom(
            originX,
            originY,
            totalWidth,
            HeaderHeight,
            innerRadius,
            Tokens.SurfaceHeader,
            roundTop: true,
            roundBottom: false
        );

        if (_headerTrimmed.Length != Columns.Count)
            _headerTrimmed = new bool[Columns.Count];
        else
            Array.Clear(_headerTrimmed);

        int x = originX;
        for (int c = 0; c < Columns.Count && c < colWidths.Length; c++)
        {
            var col = Columns[c];
            int cw = colWidths[c];

            if (col.IsSelectionColumn)
            {
                PaintSelectAllHeader(ctx, x, originY, cw);
            }
            else if (col.HeaderContent is { } headerControl)
            {
                RenderHeaderControl(ctx, headerControl, col, x, originY, cw);
            }
            else if (col.HeaderPaint is not null)
            {
                // Custom header content owns the whole header cell (default text + sort glyph skipped);
                // clipped so a painter can't bleed into neighbours. The painter can read SortDirection
                // from the context to draw its own sort indicator if the column stays sortable.
                var headerState = ctx.SaveState();
                ctx.SetClip(x, originY, cw, HeaderHeight);
                col.HeaderPaint(BuildHeaderPaintContext(ctx, x, originY, cw, c, col));
                ctx.RestoreState(headerState);
            }
            else
            {
                // D-6 state half (data.md header states): hover on an interactive column steps the
                // cell fill one rung above the band (restFill Header folds the band's own fill into
                // the host resolution) and raises the label to Foreground with a ForegroundSubtle
                // ghost chevron; pressed is one further step, instant; sorted keeps label + chevron
                // at Foreground.
                bool interactive = (IsSortable && col.Sortable) || col.HeaderClick is not null;
                bool hoveredHeader = interactive && c == _headerHoverCol;
                bool pressedHeader = interactive && c == _headerPressCol;
                if (pressedHeader)
                    ctx.FillRectangle(x, originY, cw, HeaderHeight, Tokens.PressStepFor(HostSurface, SurfaceLevel.Header));
                else if (hoveredHeader)
                    ctx.FillRectangle(x, originY, cw, HeaderHeight, Tokens.HoverStepFor(HostSurface, SurfaceLevel.Header));

                bool sorted = c == _sortColumn && col.SortDirection is not null;
                bool ownsIcon = c == _sortColumn && _sortOpacity > 0.01f;
                bool ghostChevron = !ownsIcon && hoveredHeader && IsSortable && col.Sortable;
                // Reserve on ownership (not opacity, so text keeps a stable width across the fade)
                // or on the hover ghost, so the label never overlaps the chevron slot.
                int sortReserve = c == _sortColumn || ghostChevron ? (int)SortIconSize + 4 : 0;
                // Centred headers must reserve on BOTH sides — the chevron always renders on the
                // right, so a one-sided reservation shifts a centred label's midpoint away from
                // cw/2 whenever the reservation appears or disappears (rest → hover → sorted).
                // Left/Right stay one-sided since their anchor edge never moves.
                bool centered = col.EffectiveHeaderAlignment == DataGridColumnAlignment.Center;
                int leftReserve = centered ? sortReserve : 0;
                int textRoom = cw - CellPaddingH * 2 - leftReserve - sortReserve;
                // Rendered as authored — data.md:75 headers are sentence case; an ALL-CAPS
                // transform here forced a casing the spec bans (D-6's casing half).
                var label = TextFit.CutEnd(
                    col.Header,
                    textRoom,
                    text => ThemeRenderer.MeasureText(ctx, text, Tokens.FontSizeSm, Tokens.FontWeightBold).Width,
                    col.MinHeaderChars
                );
                _headerTrimmed[c] = label != col.Header;

                ThemeRenderer.DrawText(
                    ctx,
                    label,
                    hoveredHeader || sorted ? Tokens.Foreground : Tokens.ForegroundMuted,
                    x + CellPaddingH + leftReserve,
                    originY,
                    textRoom,
                    HeaderHeight,
                    Tokens.FontSizeSm,
                    Tokens.FontWeightBold,
                    hAlign: HAlign(col.EffectiveHeaderAlignment),
                    vAlign: 1,
                    trim: true
                );

                if (ownsIcon)
                {
                    float iconX = x + cw - CellPaddingH - SortIconSize;
                    float iconY = originY + (HeaderHeight - SortIconSize) / 2f;
                    var glyph = sorted ? Tokens.Foreground : Tokens.ForegroundMuted;
                    IconPainter.Stroke(
                        ctx,
                        IconKind.ArrowUp,
                        iconX,
                        iconY,
                        SortIconSize,
                        glyph.WithAlpha((byte)(glyph.A * _sortOpacity)),
                        rotationDeg: _sortAngle.Current
                    );
                }
                else if (ghostChevron)
                {
                    float iconX = x + cw - CellPaddingH - SortIconSize;
                    float iconY = originY + (HeaderHeight - SortIconSize) / 2f;
                    IconPainter.Stroke(ctx, IconKind.ArrowUp, iconX, iconY, SortIconSize, Tokens.ForegroundSubtle);
                }
            }

            if (c == _headerFocusCol && IsFocusVisible)
                PaintHeaderFocusRing(ctx, x, originY, cw);

            if (c < Columns.Count - 1)
                ThemeRenderer.DrawDivider(ctx, x + cw, originY, x + cw, originY + HeaderHeight);

            x += cw;
        }

        ThemeRenderer.DrawDivider(ctx, originX, originY + HeaderHeight, originX + totalWidth, originY + HeaderHeight);
    }

    // §6 focus-visible ring (1px BorderFocus + Primary halo) scoped to the keyboard-focused header
    // cell — the same two-part face treatment Calendar's grid focus uses — composing OVER the D-6
    // hover/pressed/sorted fills, which paint before it in the column loop above.
    private void PaintHeaderFocusRing(IDrawingContext ctx, int x, int originY, int cw)
    {
        ctx.DrawRoundedRect(x + 2f, originY + 2f, cw - 4f, HeaderHeight - 4f, Tokens.RadiusSm, Tokens.BorderFocus, 1f);
        var halo = Tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        ctx.DrawRoundedRect(x, originY, cw, HeaderHeight, Tokens.RadiusSm + 2f, halo, ThemeTokens.FocusHaloWidth);
    }

    private DataGridCellPaintContext BuildCellPaintContext(
        IDrawingContext ctx,
        int x,
        int rowY,
        int cw,
        object item,
        int displayRow,
        int srcIdx,
        int col,
        bool selected,
        bool hovered
    )
    {
        (int X, int Y)? mouse = displayRow == _hoveredRow && col == _hoverCol ? (_hoverX - x, _hoverY - rowY) : null;
        return new DataGridCellPaintContext
        {
            Context = ctx,
            Bounds = new Layout.Rectangle(x, rowY, cw, RowHeight),
            Padding = CellPaddingH,
            RowItem = item,
            RowIndex = srcIdx,
            ColumnIndex = col,
            IsSelected = selected,
            IsRowHovered = hovered,
            Enabled = Enabled,
            Editable = CanEditColumn(Columns[col]),
            Tokens = Tokens,
            MousePosition = mouse,
        };
    }

    private DataGridHeaderPaintContext BuildHeaderPaintContext(
        IDrawingContext ctx,
        int x,
        int originY,
        int cw,
        int col,
        DataGridColumn column
    )
    {
        bool hovered = col == _headerHoverCol;
        (int X, int Y)? mouse = hovered ? (_hoverX - x, _hoverY - originY) : null;
        return new DataGridHeaderPaintContext
        {
            Context = ctx,
            Bounds = new Layout.Rectangle(x, originY, cw, HeaderHeight),
            Padding = HeaderPaddingH,
            ColumnIndex = col,
            Header = column.Header,
            SortDirection = column.SortDirection,
            IsHovered = hovered,
            Enabled = Enabled,
            Tokens = Tokens,
            MousePosition = mouse,
        };
    }

    // Grid-local rectangle of a header cell: the running x-offset of the column plus its width, at
    // the header band's top (the painter's content-area origin). Used to map a header click to
    // cell-local coordinates.
    // header cell Y == BorderWidth; render and hit-test both anchor there (grid has no padding)
    private Layout.Rectangle HeaderCellRect(int col, int originX, int[] colWidths)
    {
        int cx = originX;
        for (int c = 0; c < col && c < colWidths.Length; c++)
            cx += colWidths[c];
        int w = col >= 0 && col < colWidths.Length ? colWidths[col] : 0;
        return new Layout.Rectangle(cx, BorderWidth, w, HeaderHeight);
    }

    private void DrawRows(IDrawingContext ctx, int[] colWidths, int totalWidth, int totalHeight, int originX, int originY)
    {
        if (_itemsSource is null || _itemsSource.Count == 0)
            return;

        int dataAreaTop = originY + HeaderHeight;
        int dataAreaHeight = DataAreaHeight;
        if (dataAreaHeight <= 0)
            return;

        int reserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
        var state = ctx.SaveState();
        ctx.SetClip(originX, dataAreaTop + 1, totalWidth + reserve, dataAreaHeight - 1);

        bool overflowing = reserve > 0;
        (int firstVisible, int lastVisible) = RowWindow.Compute(_scroller.Offset, dataAreaHeight, RowHeight, _itemsSource.Count);

        for (int i = firstVisible; i <= lastVisible && i < _itemsSource.Count; i++)
        {
            int rowY = dataAreaTop + i * RowHeight - _scroller.Offset;
            int srcIdx = SourceIndex(i);
            var item = _itemsSource[srcIdx];
            bool rowSelected = IsRowSelected(srcIdx);
            // ShowSelectionHighlight gates the VISUAL only; rowSelected stays logical so a row that is
            // selected-but-not-highlighted still hovers and is reported to custom cell painters. The
            // checkbox selection column no longer suppresses this (G9) — SelectionFill paints
            // regardless of whether the column is showing.
            bool showRowSel = rowSelected && ShowSelectionHighlight;
            bool isHovered = i == _hoveredRow;
            bool isAlternate = AlternativeMode && i % 2 == 1;

            // Row-level background: the neutral hover/stripe step paints first (beneath), then the
            // constant SelectionFill composites on top — hover is no longer mutually exclusive with
            // selection (data.md: "hover paints its neutral surface step beneath the constant fill").
            if (isHovered && Enabled)
                ctx.FillRectangle(originX, rowY, totalWidth, RowHeight, Tokens.Surface2);
            else if (isAlternate)
                ctx.FillRectangle(originX, rowY, totalWidth, RowHeight, Tokens.Surface1);

            if (showRowSel)
                PaintSelectionFill(ctx, originX, rowY, totalWidth);

            int x = originX;
            for (int c = 0; c < Columns.Count && c < colWidths.Length; c++)
            {
                var col = Columns[c];
                int cw = colWidths[c];

                // Cell / column selection paints just the affected cell.
                if (ShowSelectionHighlight && IsCellSelected(srcIdx, c))
                    PaintSelectionFill(ctx, x, rowY, cw);
                else if (ShowSelectionHighlight && IsColumnSelected(c))
                    PaintSelectionFill(ctx, x, rowY, cw);

                if (col.IsSelectionColumn)
                {
                    // Grid-managed checkbox column: reflects row selection, independent of the row item.
                    PaintSelectionCell(ctx, srcIdx, x, rowY, cw, isHovered);
                }
                else if (item is not null && col.CellControl is not null)
                {
                    // A live control hosted in the cell owns the whole rendering (default text/checkbox
                    // skipped); rendered through the box-model pipeline, clipped to the cell. Inset by
                    // CellContentRect — the SAME rect CellControlHit/CellControlLocal use, so a click
                    // always lands exactly where the control was drawn.
                    var contentRect = CellContentRect(x, rowY, cw, RowHeight);
                    RenderCellControl(
                        ctx,
                        GetOrCreateCellControl(col, item),
                        contentRect.X,
                        contentRect.Y,
                        contentRect.Width,
                        contentRect.Height
                    );
                }
                else if (item is not null && col.CustomPaint is not null)
                {
                    // Clip to the cell so a painter can't bleed into neighbours; intersects the
                    // data-area clip already pushed above and unwinds on RestoreState.
                    var cellState = ctx.SaveState();
                    ctx.SetClip(x, rowY, cw, RowHeight);
                    col.CustomPaint(BuildCellPaintContext(ctx, x, rowY, cw, item, i, srcIdx, c, rowSelected, isHovered));
                    ctx.RestoreState(cellState);
                }
                else if (item is not null && col.DisplayPaint is not null)
                {
                    // An editable column's at-rest face (mono/chip): same clipped paint as CustomPaint,
                    // but the column stays editable and the inline editor overlays this while editing.
                    var cellState = ctx.SaveState();
                    ctx.SetClip(x, rowY, cw, RowHeight);
                    col.DisplayPaint(BuildCellPaintContext(ctx, x, rowY, cw, item, i, srcIdx, c, rowSelected, isHovered));
                    ctx.RestoreState(cellState);
                }
                else if (item is not null && col.Editor == EditorKind.Checkbox)
                {
                    DrawCheckboxGlyph(
                        ctx,
                        x,
                        rowY,
                        cw,
                        col.Alignment,
                        col.GetEditValue?.Invoke(item) is true,
                        isHovered,
                        CanEditColumn(col)
                    );
                }
                else if (item is not null && col.ValueGetter is not null)
                {
                    var text = col.ValueGetter(item);
                    // Normal foreground on the muted selection tint (Primary.Foreground was for the
                    // old solid-accent fill and would be unreadable on the lighter tint).
                    var textColor = Tokens.Foreground;
                    ThemeRenderer.DrawText(
                        ctx,
                        text,
                        textColor,
                        x + CellPaddingH,
                        rowY,
                        cw - CellPaddingH * 2,
                        RowHeight,
                        Tokens.FontSizeMd,
                        Tokens.FontWeightNormal,
                        hAlign: HAlign(col.Alignment),
                        vAlign: 1,
                        trim: true
                    );
                }

                if (c < Columns.Count - 1)
                    ThemeRenderer.DrawDivider(ctx, x + cw, rowY, x + cw, rowY + RowHeight);

                x += cw;
            }
        }

        // Fewer rows than the data area holds: the loop above only rules separators down to the
        // last row, leaving the empty space below un-ruled. Continue each boundary to the data-area
        // bottom, reusing the SAME accumulated colWidths offsets so it lines up with the in-loop
        // separators pixel-for-pixel. Still inside the clip pushed above, so the frame's rounded
        // bottom corners stay round — no new clip is pushed here.
        if (ContentHeight < dataAreaHeight)
        {
            int extTop = dataAreaTop + ContentHeight;
            int extBottom = dataAreaTop + dataAreaHeight;
            int ex = originX;
            for (int c = 0; c < Columns.Count && c < colWidths.Length; c++)
            {
                int cw = colWidths[c];
                if (c < Columns.Count - 1)
                    ThemeRenderer.DrawDivider(ctx, ex + cw, extTop, ex + cw, extBottom);
                ex += cw;
            }
        }

        if (DropHighlightIndex >= 0)
            DrawDropHighlight(ctx, originX, dataAreaTop, totalWidth, firstVisible, lastVisible);

        // Scrollbar thumb
        if (overflowing)
        {
            _scrollbarTrack = new Layout.Rectangle(
                originX + totalWidth,
                dataAreaTop,
                ScrollbarPainter.StripWidth,
                dataAreaHeight
            );
            _scrollbar.Paint(ctx, _scrollbarTrack, _scroller.Offset, ContentHeight, dataAreaHeight, Tokens);
            if (_scrollbar.IsAnimating || _scroller.IsAnimating)
                Invalidate();
        }

        ctx.RestoreState(state);
    }

    // ── Sort icon animation ──

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool scrolling = _scroller.Tick(deltaMs, MaxScroll);
        bool angleAnimating = _sortAngle.Tick(deltaMs);
        bool fading = TickSortOpacity(deltaMs);
        bool pulsing = TickSkeletonPulse(deltaMs);
        if (_sortOpacityTarget <= 0f && _sortOpacity <= 0.01f)
            _sortColumn = -1; // released once the fade-out has settled

        Invalidate();

        if (!scrolling && !angleAnimating && !fading && !pulsing)
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    private bool TickSkeletonPulse(float deltaMs)
    {
        if (!_isBusy || !MotionSettings.AnimationsEnabled)
            return false;
        // The Skeleton control's cycle (2s); wrap keeps the phase bounded.
        _skeletonPulse += deltaMs / (float)SkeletonPulseCycle.TotalMilliseconds;
        if (_skeletonPulse >= 1f)
            _skeletonPulse -= 1f;
        return true;
    }

    private static readonly TimeSpan SkeletonPulseCycle = TimeSpan.FromSeconds(2);

    private bool TickSortOpacity(float deltaMs)
    {
        if (MathF.Abs(_sortOpacity - _sortOpacityTarget) <= 0.01f)
        {
            _sortOpacity = _sortOpacityTarget;
            return false;
        }
        float factor = 1f - MathF.Pow(0.6f, deltaMs / 16f);
        _sortOpacity += (_sortOpacityTarget - _sortOpacity) * factor;
        return true;
    }

    private void BeginSortAnimation(int columnIndex, SortDirection? direction)
    {
        if (direction is null)
        {
            if (_sortColumn != columnIndex)
                return; // clearing a column that doesn't own the icon — nothing to animate
            _sortOpacityTarget = 0f; // fade out, keep drawing until settled
        }
        else
        {
            float angle = direction == SortDirection.Ascending ? 0f : 180f;
            if (_sortColumn == columnIndex)
            {
                _sortAngle.To(angle); // same column toggled — spin
                _sortOpacityTarget = 1f;
            }
            else
            {
                _sortColumn = columnIndex; // new owner — snap angle, fade in
                _sortAngle.Snap(angle);
                _sortOpacity = 0f;
                _sortOpacityTarget = 1f;
            }
        }
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
    }

    private void EnsureSortStateInitialized()
    {
        if (_sortStateInitialized)
            return;
        _sortStateInitialized = true;
        for (int i = 0; i < Columns.Count; i++)
        {
            if (Columns[i].SortDirection is { } dir)
            {
                _sortColumn = i;
                _sortAngle.Snap(dir == SortDirection.Ascending ? 0f : 180f);
                _sortOpacity = 1f;
                _sortOpacityTarget = 1f;
                break;
            }
        }
    }

    // ── Sort ──

    private int SourceIndex(int displayRow) => _sortedIndices is not null ? _sortedIndices[displayRow] : displayRow;

    /// <summary>The SOURCE row indices in the order the grid draws them: the current sort's order, or source order when
    /// unsorted. What a consumer walks for "next row" so it follows the screen.</summary>
    public IReadOnlyList<int> DisplayOrder
    {
        get
        {
            int count = _itemsSource?.Count ?? 0;
            return new OrderSnapshot(count, _sortedIndices?.Length == count ? _sortedIndices : null);
        }
    }

    // Sort publishes a fresh array. Keep snapshots stable without exposing a mutable
    // array or materializing an identity permutation for the unsorted case.
    private sealed class OrderSnapshot(int count, int[]? sorted) : IReadOnlyList<int>
    {
        public int Count => count;
        public int this[int index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfNegative(index);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
                return sorted is null ? index : sorted[index];
            }
        }

        public IEnumerator<int> GetEnumerator()
        {
            for (int i = 0; i < count; i++)
                yield return sorted is null ? i : sorted[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // The keys live in native memory for the length of one sort: nothing is pooled or kept between
    // sorts, and a large column adds no array to the managed heap.
    private unsafe void SortByNumber(int[] indices, Func<object?, double?> read, SortDirection direction)
    {
        int count = indices.Length;
        double* keys = (double*)NativeMemory.Alloc((nuint)count, sizeof(double));
        try
        {
            bool[]? missing = null;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (read(_itemsSource![i]) is double key)
                        keys[i] = key;
                    else
                        (missing ??= new bool[count])[i] = true;
                }
            }
            catch (IndexOutOfRangeException)
            {
                throw new ArgumentException("The sort key accessed an invalid index.");
            }
            catch (Exception error)
            {
                throw new InvalidOperationException("Failed to compare two elements in the array.", error);
            }
            Array.Sort(
                indices,
                (a, b) =>
                {
                    int result =
                        missing is not null && (missing[a] || missing[b])
                            ? missing[b].CompareTo(missing[a])
                            : keys[a].CompareTo(keys[b]);
                    return direction == SortDirection.Descending ? -result : result;
                }
            );
        }
        finally
        {
            NativeMemory.Free(keys);
        }
    }

    private void ApplySort(DataGridColumn column, SortDirection? direction)
    {
        if (!SortsItems)
        {
            _sortedIndices = null;
            return;
        }

        if (_itemsSource is null || _itemsSource.Count == 0 || direction is null || column.ValueGetter is null)
        {
            _sortedIndices = null;
            return;
        }

        int count = _itemsSource.Count;
        var indices = new int[count];
        for (int i = 0; i < count; i++)
            indices[i] = i;

        // Snapshot keys for this sort only. Missing rows sort before all numbers, including NaN.
        if (count > 1 && column.NumberReader is { } read)
        {
            SortByNumber(indices, read, direction.Value);
            _sortedIndices = indices;
            return;
        }

        var getter = column.ValueGetter;
        var keyGetter = column.SortKey;
        Array.Sort(
            indices,
            (a, b) =>
            {
                var oa = _itemsSource[a];
                var ob = _itemsSource[b];
                int cmp;
                if (keyGetter is not null)
                    cmp = CompareSortKeys(oa is null ? null : keyGetter(oa), ob is null ? null : keyGetter(ob));
                else
                {
                    var va = oa is { } ia ? getter(ia) : "";
                    var vb = ob is { } ib ? getter(ib) : "";
                    cmp = string.Compare(va, vb, StringComparison.OrdinalIgnoreCase);
                }
                return direction == SortDirection.Descending ? -cmp : cmp;
            }
        );

        _sortedIndices = indices;
    }

    private static int CompareSortKeys(object? a, object? b)
    {
        if (a is null && b is null)
            return 0;
        if (a is null)
            return -1;
        if (b is null)
            return 1;
        if (a.GetType() == b.GetType() && a is IComparable comparable)
            return comparable.CompareTo(b);
        return string.Compare(a.ToString(), b.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    // ── Alignment ──

    /// <summary>Maps a column alignment to the <c>IDrawingContext.DrawText</c> hAlign code (0=left, 1=center, 2=right).</summary>
    private static int HAlign(DataGridColumnAlignment a) =>
        a switch
        {
            DataGridColumnAlignment.Center => 1,
            DataGridColumnAlignment.Right => 2,
            _ => 0,
        };

    // ── Column width calculation ──

    /// <summary>
    /// Whether the grid, at its current size, draws the text of the cell at display row <paramref name="row"/> and
    /// <paramref name="column"/> cut. Only plain text cells (a <see cref="DataGridColumn.ValueGetter"/> and no custom
    /// paint, hosted control or checkbox) can be cut; false while the grid has no width.
    /// </summary>
    public bool IsCellTrimmed(int row, int column)
    {
        int width = ContentWidth - Padding.Horizontal;
        if (width <= 0 || column < 0 || column >= Columns.Count || _itemsSource is null || row < 0 || row >= _itemsSource.Count)
            return false;
        var col = Columns[column];
        if (
            col.IsSelectionColumn
            || col.CellControl is not null
            || col.CustomPaint is not null
            || col.DisplayPaint is not null
            || col.Editor == EditorKind.Checkbox
            || col.ValueGetter is null
            || _itemsSource[SourceIndex(row)] is not { } item
        )
            return false;
        int reserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
        var widths = CalculateColumnWidths(width - reserve);
        if (column >= widths.Length)
            return false;
        int room = widths[column] - CellPaddingH * 2;
        return ThemeRenderer.MeasureText(col.ValueGetter(item), Tokens.FontSizeMd, Tokens.FontWeightNormal).Width > room;
    }

    internal int[] ColumnWidthsForTest(int totalWidth) => CalculateColumnWidths(totalWidth);

    private int[] CalculateColumnWidths(int totalWidth)
    {
        if (Columns.Count == 0)
            return [];

        var widths = new int[Columns.Count];
        var floors = new int[Columns.Count];
        for (int i = 0; i < Columns.Count; i++)
            floors[i] = ColumnFloor(Columns[i]);

        // A flex column whose share falls below its header floor is held at the floor and the others share what is
        // left, repeated until no share falls below its floor.
        var held = new bool[Columns.Count];
        int remaining;
        int flexTotal;
        while (true)
        {
            int fixedTotal = 0;
            flexTotal = 0;
            for (int i = 0; i < Columns.Count; i++)
            {
                if (Columns[i].Flex > 0 && !held[i])
                    flexTotal += Columns[i].Flex;
                else
                    fixedTotal += Columns[i].Flex > 0 ? floors[i] : Math.Max(Columns[i].Width, floors[i]);
            }
            remaining = Math.Max(0, totalWidth - fixedTotal);

            bool newlyHeld = false;
            for (int i = 0; i < Columns.Count; i++)
            {
                if (Columns[i].Flex > 0 && !held[i] && remaining * Columns[i].Flex / flexTotal < floors[i])
                {
                    held[i] = true;
                    newlyHeld = true;
                }
            }
            if (!newlyHeld)
                break;
        }

        int flexAllocated = 0;
        int lastFlexIndex = -1;

        for (int i = 0; i < Columns.Count; i++)
        {
            if (Columns[i].Flex > 0 && !held[i] && flexTotal > 0)
            {
                widths[i] = remaining * Columns[i].Flex / flexTotal;
                flexAllocated += widths[i];
                lastFlexIndex = i;
            }
            else
            {
                widths[i] = Columns[i].Flex > 0 ? floors[i] : Math.Max(Columns[i].Width, floors[i]);
            }
        }

        if (lastFlexIndex >= 0)
            widths[lastFlexIndex] += remaining - flexAllocated;

        return widths;
    }

    // The wider of a flex column's MinWidth and the width that shows MinHeaderChars of the header plus "…", the cell
    // padding and the sort glyph's slot.
    private int ColumnFloor(DataGridColumn column) => Math.Max(column.Flex > 0 ? column.MinWidth : 0, HeaderFloor(column));

    private int HeaderFloor(DataGridColumn column)
    {
        if (column.MinHeaderChars <= 0 || column.Header.Length == 0 || column.IsSelectionColumn)
            return 0;
        var floorText =
            column.Header.Length <= column.MinHeaderChars ? column.Header : column.Header[..column.MinHeaderChars] + "…";
        int text = (int)MathF.Ceiling(ThemeRenderer.MeasureText(floorText, Tokens.FontSizeSm, Tokens.FontWeightBold).Width);
        int sortSlot = IsSortable && column.Sortable ? (int)SortIconSize + 4 : 0;
        if (column.EffectiveHeaderAlignment == DataGridColumnAlignment.Center)
            sortSlot *= 2;
        return text + CellPaddingH * 2 + sortSlot;
    }

    // ── Hit testing ──

    private int RowFromY(int y, int contentOriginY) => (y - contentOriginY - HeaderHeight + _scroller.Offset) / RowHeight;

    private static int ColumnFromX(int x, int contentOriginX, int[] colWidths)
    {
        int cx = contentOriginX;
        for (int c = 0; c < colWidths.Length; c++)
        {
            cx += colWidths[c];
            if (x < cx)
                return c;
        }
        return -1;
    }

    private bool InScrollbarStrip(int x) =>
        ContentHeight > DataAreaHeight && x >= _scrollbarTrack.X && x < _scrollbarTrack.X + _scrollbarTrack.Width;

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        if (_scrollbar.IsDragging)
        {
            _scroller.SnapTo(
                Math.Clamp(RestOffset(_scrollbar.DragTo(_scrollbarTrack, x, y, ContentHeight, DataAreaHeight)), 0, MaxScroll)
            );
            Invalidate();
            return;
        }

        if (
            _pressedHeaderControl is { } dragTarget
            && _pressedHeaderCol >= 0
            && _pressedHeaderCol < Columns.Count
            && Columns[_pressedHeaderCol].HeaderContent == dragTarget
        )
        {
            int dbw = BorderWidth;
            int dReserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
            var dWidths = CalculateColumnWidths(ContentWidth - dReserve);
            var dcell = HeaderCellRect(_pressedHeaderCol, dbw, dWidths);
            int dlx = x - dcell.X,
                dly = y - dcell.Y;
            bool over = (y >= dbw && y <= dbw + HeaderHeight) && ColumnFromX(x, dbw, dWidths) == _pressedHeaderCol;
            dragTarget.OnMouseMove(dlx, dly);
            dragTarget.IsPressed = over;
            Invalidate();
            return;
        }

        if (_pressedCellControl is { } cellDragTarget && _pressedCellHost is { } cellDragHost && _pressedCellCol >= 0)
        {
            // Forward the drag with coords matching the press; keep IsPressed so a held control (e.g. a
            // Slider, which only updates while pressed) tracks the pointer even past the cell edge.
            var (dlx, dly) = CellControlLocal(cellDragTarget, cellDragHost, _pressedCellRow, _pressedCellCol, x, y);
            cellDragTarget.OnMouseMove(dlx, dly);
            Invalidate();
            return;
        }

        bool hoverChanged = MaxScroll > 0 ? _scrollbar.UpdateHover(_scrollbarTrack, x, y) : _scrollbar.ClearHover();
        if (hoverChanged)
            Invalidate();

        int bw = BorderWidth;
        bool inHeader = y >= bw && y <= bw + HeaderHeight;

        if (inHeader)
        {
            if (_hoveredCellControl is { } leftCell)
            {
                leftCell.IsHovered = false;
                leftCell.OnMouseLeave();
                _hoveredCellControl = null;
                Invalidate();
            }

            int mouseReserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
            var colWidths = CalculateColumnWidths(ContentWidth - mouseReserve);
            int hcol = ColumnFromX(x, bw, colWidths);
            bool validHcol = hcol >= 0 && hcol < Columns.Count;

            // Hand cursor over a sortable column OR a custom-header click target.
            bool wantHand = validHcol && ((IsSortable && Columns[hcol].Sortable) || Columns[hcol].HeaderClick is not null);
            if (wantHand != _cursorIsHand)
            {
                _cursorIsHand = wantHand;
                Cursor = wantHand ? CursorType.Hand : CursorType.Arrow;
            }

            // Header hover for custom header painters (region hover via MousePosition). An interactive
            // header column repaints on every move; others only when the hovered header cell changes.
            int newHeaderCol = validHcol ? hcol : -1;
            bool headerInteractive = validHcol && Columns[hcol].HeaderClick is not null;
            bool repaint = newHeaderCol != _headerHoverCol || headerInteractive;
            _headerHoverCol = newHeaderCol;
            _hoverX = x;
            _hoverY = y;

            if (_hoveredRow != -1 || _hoverCol != -1)
            {
                _hoveredRow = -1;
                _hoverCol = -1;
                repaint = true;
            }

            // Forward hover to a hosted header control (and let its Cursor win).
            Control? hostHover = null;
            if (validHcol && Columns[hcol].HeaderContent is { } moveHost)
            {
                var (target, lx, ly) = HeaderControlHit(moveHost, hcol, x, y, colWidths, bw);
                hostHover = target;
                target.OnMouseMove(lx, ly);
                if (target.Cursor == CursorType.Hand && !_cursorIsHand)
                {
                    _cursorIsHand = true;
                    Cursor = CursorType.Hand;
                }
            }
            if (!ReferenceEquals(hostHover, _hoveredHeaderControl))
            {
                if (_hoveredHeaderControl is { } old)
                {
                    old.IsHovered = false;
                    old.OnMouseLeave();
                }
                _hoveredHeaderControl = hostHover;
                if (hostHover is { } nh)
                {
                    nh.IsHovered = true;
                    nh.OnMouseEnter();
                }
                Invalidate();
            }

            ShowSharedTooltip(HeaderTooltip(newHeaderCol));
            if (repaint)
                Invalidate();
            return;
        }

        if (_cursorIsHand)
        {
            _cursorIsHand = false;
            Cursor = CursorType.Arrow;
        }

        int row = RowFromY(y, bw);
        int count = _itemsSource?.Count ?? 0;
        int newHovered = !_scrollbar.IsHovered && row >= 0 && row < count ? row : -1;

        int mvReserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
        var mvWidths = CalculateColumnWidths(ContentWidth - mvReserve);
        int newCol = newHovered >= 0 ? ColumnFromX(x, bw, mvWidths) : -1;

        // Forward hover to a hosted cell control (and let its Cursor win); manage enter/leave.
        Control? cellHostHover = null;
        if (newHovered >= 0 && ColumnHostsCellControl(newCol) && EditItem(newHovered) is { } hoverItem)
        {
            var host = GetOrCreateCellControl(Columns[newCol], hoverItem);
            var (target, lx, ly) = CellControlHit(host, newHovered, newCol, x, y);
            cellHostHover = target;
            target.OnMouseMove(lx, ly);
            if (target.Cursor == CursorType.Hand && !_cursorIsHand)
            {
                _cursorIsHand = true;
                Cursor = CursorType.Hand;
            }
        }
        if (!ReferenceEquals(cellHostHover, _hoveredCellControl))
        {
            if (_hoveredCellControl is { } oldHover)
            {
                oldHover.IsHovered = false;
                oldHover.OnMouseLeave();
            }
            _hoveredCellControl = cellHostHover;
            if (cellHostHover is { } newHover)
            {
                newHover.IsHovered = true;
                newHover.OnMouseEnter();
            }
            Invalidate();
        }

        bool interactive =
            (newCol >= 0 && newCol < Columns.Count && Columns[newCol].CustomClick is not null) || cellHostHover is not null;

        bool cellChanged = newHovered != _hoveredRow || newCol != _hoverCol;
        bool changed = cellChanged || _headerHoverCol != -1;
        _hoveredRow = newHovered;
        _hoverCol = newCol;
        if (cellChanged)
            SyncCellTooltip(newHovered, newCol);
        _headerHoverCol = -1; // moved out of the header band
        _hoverX = x;
        _hoverY = y;

        // Interactive custom columns repaint on every move so a cell painter can follow the
        // pointer (region hover). All other columns repaint only when the hovered cell changes.
        if (changed || interactive)
            Invalidate();
    }

    /// <summary>
    /// Points the one shared tooltip at the hovered cell's <see cref="DataGridColumn.TooltipGetter"/> text.
    /// Only the text changes between cells: re-assigning <see cref="Popover.Target"/> detaches and
    /// re-attaches, which cancels the hover and closes the tip (the rule <c>SegmentedControl</c> follows).
    /// </summary>
    private void SyncCellTooltip(int row, int col) =>
        ShowSharedTooltip(
            row >= 0 && col >= 0 && col < Columns.Count && Columns[col].TooltipGetter is { } getter && EditItem(row) is { } item
                ? getter(item)
                : null
        );

    /// <summary>The whole header of a column whose header was drawn cut, else null.</summary>
    private string? HeaderTooltip(int col) =>
        col >= 0 && col < Columns.Count && col < _headerTrimmed.Length && _headerTrimmed[col] ? Columns[col].Header : null;

    internal string? HeaderTooltipForTest(int column) => HeaderTooltip(column);

    internal int DataAreaHeightForTest => DataAreaHeight;

    internal int ScrollTargetForTest => (int)_scroller.Target;

    private void ShowSharedTooltip(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            if (_cellTooltip is not null)
                _cellTooltip.Target = null;
            return;
        }

        // MaxWidth is in logical pixels; the overlays contract caps a tooltip at 320 and wraps longer text.
        _cellTooltip ??= new Tooltip { MaxWidth = 320 };
        _cellTooltip.Text = text;
        if (!ReferenceEquals(_cellTooltip.Target, this))
        {
            _cellTooltip.Target = this;
            _cellTooltip.BeginHover(); // attached under the pointer: its MouseEntered has already passed
        }
    }

    internal Tooltip? CellTooltipForTest => _cellTooltip;

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        SyncCellTooltip(-1, -1);

        if (_scrollbar.ClearHover())
            Invalidate();

        if (_cursorIsHand)
        {
            _cursorIsHand = false;
            Cursor = CursorType.Arrow;
        }

        if (_hoveredHeaderControl is { } hc)
        {
            hc.IsHovered = false;
            hc.OnMouseLeave();
            _hoveredHeaderControl = null;
            Invalidate();
        }

        if (_hoveredCellControl is { } cellHc)
        {
            cellHc.IsHovered = false;
            cellHc.OnMouseLeave();
            _hoveredCellControl = null;
            Invalidate();
        }

        if (_hoveredRow != -1 || _hoverCol != -1 || _headerHoverCol != -1 || _headerPressCol != -1)
        {
            _hoveredRow = -1;
            _hoverCol = -1;
            _headerHoverCol = -1;
            _headerPressCol = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);

        if (_isBusy)
            return; // §6 Busy row: input ignored — skeleton rows are not rows

        ExitHeaderFocus(); // pointer input takes over from the Ctrl+Up header mode

        // A painted editor (TextBox or NumberInput) has no visible HWND of its own, so its clicks
        // arrive here rather than at a native EDIT: a press inside the editor rect routes to the
        // hosted editor instead of falling through to the cell paths, which would commit-and-close
        // the very session the click belongs to. Both buttons forward — left places the caret, right
        // opens the field's own cut/copy/paste menu — so this sits above the right-button branch.
        if (
            button is MouseButton.Left or MouseButton.Right
            && _editing
            && (_editTextBox is not null || _editNumber is not null)
            && _editorHost is { IsOpen: true } openEditorHost
        )
        {
            var editorRect = openEditorHost.EditorRect;
            if (x >= editorRect.X && x < editorRect.Right && y >= editorRect.Y && y < editorRect.Bottom)
            {
                if (openEditorHost.HitTest(x, y) is { } editorHit)
                    editorHit.Target.OnMouseDown(button, editorHit.X, editorHit.Y);
                RefocusInlineEditorField();
                return;
            }
        }

        if (button == MouseButton.Right)
        {
            CommitEditOnFocusLoss();
            if (InScrollbarStrip(x))
                return;
            int rbw = BorderWidth;
            int row = RowFromY(y, rbw);
            int rcount = _itemsSource?.Count ?? 0;
            if (row >= 0 && row < rcount)
            {
                int rReserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
                var rWidths = CalculateColumnWidths(ContentWidth - rReserve);
                int rcol = ColumnFromX(x, rbw, rWidths);
                if (rcol < 0 || rcol >= Columns.Count)
                    rcol = Math.Clamp(_focusCol, 0, Columns.Count - 1);

                // Right-click selects the unit under the cursor — unless it's already part of the
                // selection, so right-clicking inside a multi-selection keeps it (e.g. "delete selected").
                if (!IsUnitSelected(SourceIndex(row), rcol))
                {
                    SetFocusedCell(row, rcol);
                    ApplySelection(row, rcol, ctrl: false, shift: false);
                }

                RowRightClicked?.Invoke(SelectedIndex); // backward compat
                ShowCellContextMenu(row, rcol);
            }
            else
            {
                RowRightClicked?.Invoke(-1);
            }
            return;
        }

        if (button != MouseButton.Left)
            return;

        // Captured before CancelOverlayEditors() resets combo state below: a single press that
        // lands on the cell whose dropdown is ALREADY open must be told apart from a press that
        // opens a fresh one, because CancelOverlayEditors() unconditionally fires first for every
        // left press (see the Combo activation block further down, which reads these three).
        bool comboWasOpen = _comboOpen;
        int comboWasOpenRow = _comboRow;
        int comboWasOpenCol = _comboCol;

        if (_comboOpen || _dateOpen)
            CancelOverlayEditors(); // any click on the grid dismisses an open dropdown

        if (_scrollbar.BeginDrag(_scrollbarTrack, x, y, _scroller.Offset, ContentHeight, DataAreaHeight) is int offset)
        {
            _scroller.SnapTo(Math.Clamp(RestOffset(offset), 0, MaxScroll));
            if (_scrollbar.IsDragging) // stepper clicks don't drag — capturing would leak
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            Invalidate();
            return;
        }

        EnsureSelectionColumn();

        int bw = BorderWidth;
        int clickReserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
        var colWidths = CalculateColumnWidths(ContentWidth - clickReserve);

        if (y >= bw && y <= bw + HeaderHeight)
        {
            int col = ColumnFromX(x, bw, colWidths);
            if (col < 0 || col >= Columns.Count)
                return;

            var column = Columns[col];

            if (column.IsSelectionColumn)
            {
                if (ShowSelectAllHeader)
                    ToggleCheckAll();
                Invalidate();
                return;
            }

            // A hosted header control owns the cell: route the press to it and return (no HeaderClick, no sort).
            if (column.HeaderContent is { } downHost)
            {
                var (target, lx, ly) = HeaderControlHit(downHost, col, x, y, colWidths, bw);
                _pressedHeaderControl = target;
                _pressedHeaderCol = col;
                target.IsPressed = true;
                target.OnMouseDown(MouseButton.Left, lx, ly);
                Invalidate();
                return;
            }

            // Custom header click (a header checkbox/button/link). Routed BEFORE the sort gate so it
            // fires even on non-sortable columns; Handled = true suppresses the default sort toggle.
            if (column.HeaderClick is { } onHeaderClick)
            {
                var hcell = HeaderCellRect(col, bw, colWidths);
                var hctx = new DataGridHeaderMouseContext
                {
                    Grid = this,
                    ColumnIndex = col,
                    Header = column.Header,
                    LocalX = x - hcell.X,
                    LocalY = y - hcell.Y,
                    Bounds = hcell,
                    Button = MouseButton.Left,
                };
                onHeaderClick(hctx);
                // A header click (checkbox/button toggle) likely changed visual state — repaint
                // regardless of Handled, so feedback shows even when the click doesn't fall through
                // to the sort path (which would otherwise repaint).
                Invalidate();
                if (hctx.Handled)
                    return;
            }

            if (!IsSortable)
                return;
            if (!column.Sortable)
                return;

            _headerPressCol = col; // pressed fill, instant (data.md header pressed); cleared on release/leave
            CycleSort(col);
        }
        else
        {
            int row = RowFromY(y, bw);
            int count = _itemsSource?.Count ?? 0;
            if (row >= 0 && row < count)
            {
                int col = ColumnFromX(x, bw, colWidths);
                if (col < 0 || col >= Columns.Count)
                    col = Math.Clamp(_focusCol, 0, Columns.Count - 1);

                if (col >= 0 && col < Columns.Count && Columns[col].IsSelectionColumn)
                {
                    // Toggles the CHECKED set only (G9) — the click moves the keyboard cursor to the
                    // checkbox cell but never touches row selection (_selectedRows).
                    ToggleRowCheck(SourceIndex(row));
                    SetFocusedCell(row, col);
                    Invalidate();
                    return;
                }

                // A hosted cell control receives the press. An interactive control (focusable like a
                // Button/Slider, or mouse-driven like a RatingGroup that shows a Hand cursor) owns the
                // click and suppresses row selection; a display-only control falls through to selection.
                if (ColumnHostsCellControl(col) && EditItem(row) is { } cellItem)
                {
                    var host = GetOrCreateCellControl(Columns[col], cellItem);
                    var (target, lx, ly) = CellControlHit(host, row, col, x, y);
                    if (target.Focusable || target.Cursor == CursorType.Hand)
                    {
                        _pressedCellControl = target;
                        _pressedCellHost = host;
                        _pressedCellRow = row;
                        _pressedCellCol = col;
                        target.IsPressed = true;
                        target.OnMouseDown(MouseButton.Left, lx, ly);
                        // Capture to the GRID (overriding any self-capture the control just took, e.g.
                        // Slider) so drag moves route back here and are re-forwarded with correct
                        // cell-local coords — a hosted control isn't in the real tree, so the router's
                        // own captured-coordinate mapping would otherwise feed it raw window coordinates.
                        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
                        Invalidate();
                        return;
                    }
                }

                bool ctrl = InputState.IsKeyDown(0x11); // VK_CONTROL → toggle
                bool shift = InputState.IsKeyDown(0x10); // VK_SHIFT → range

                if (
                    col >= 0
                    && col < Columns.Count
                    && CanEditColumn(Columns[col])
                    && Columns[col].Editor == EditorKind.Checkbox
                    && IsWithinCheckboxGlyph(x, y, row, col, colWidths, bw)
                )
                {
                    if (_editing && !CommitEdit())
                        return;
                    ApplySelection(row, col, ctrl, shift);
                    SetFocusedCell(row, col);
                    ToggleCheckbox(Columns[col], row, col);
                    return;
                }

                // DataGrid-3: a Combo cell opens its dropdown on the SAME single press that would
                // otherwise just select it — mirrors the checkbox-glyph precedent above instead of
                // requiring the double-click Text/Number/Date still use. The press that lands on the
                // cell whose dropdown is already open (captured as comboWasOpen/-Row/-Col above,
                // before CancelOverlayEditors ran) must NOT reopen it here: CancelOverlayEditors
                // already closed it, so unconditionally reopening on this exact cell would either
                // flicker (cancel then immediate reopen) or make the dropdown undismissable (the
                // very click meant to close it reopens it instead).
                if (col >= 0 && col < Columns.Count && CanEditColumn(Columns[col]) && Columns[col].Editor == EditorKind.Combo)
                {
                    if (_editing && !CommitEdit())
                        return;
                    ApplySelection(row, col, ctrl, shift);
                    SetFocusedCell(row, col);
                    bool reopenSameCell = comboWasOpen && comboWasOpenRow == row && comboWasOpenCol == col;
                    if (!reopenSameCell)
                        OpenComboEditor(Columns[col], row, col);
                    return;
                }

                if (col >= 0 && col < Columns.Count && Columns[col].CustomClick is { } onClick)
                {
                    var cell = CellRect(row, col, EditorContentArea) ?? new Layout.Rectangle(0, 0, 0, 0);
                    var mctx = new DataGridCellMouseContext
                    {
                        Grid = this,
                        RowItem = _itemsSource?[SourceIndex(row)],
                        RowIndex = SourceIndex(row),
                        ColumnIndex = col,
                        LocalX = x - cell.X,
                        LocalY = y - cell.Y,
                        Bounds = cell,
                        Button = MouseButton.Left,
                    };
                    onClick(mctx);
                    if (mctx.Handled)
                        return;
                }

                HandleCellMouseDown(row, col, ctrl, shift);
            }
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;

        // Balance the press forwarded to a painted editor (see OnMouseDown) so the field's
        // drag-selection state releases. Pending header/cell-control presses and a scrollbar drag
        // keep their own release paths below — those presses never started inside the editor.
        if (
            _editing
            && (_editTextBox is not null || _editNumber is not null)
            && _editorHost is { IsOpen: true } editorHost
            && _pressedHeaderControl is null
            && _pressedCellControl is null
            && !_scrollbar.IsDragging
        )
        {
            if (editorHost.HitTest(x, y) is { } hit)
                hit.Target.OnMouseUp(MouseButton.Left, hit.X, hit.Y);
            return;
        }

        if (_headerPressCol != -1)
        {
            _headerPressCol = -1;
            Invalidate();
        }

        if (_pressedHeaderControl is { } pressed)
        {
            int hbw = BorderWidth;
            int hReserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
            var hWidths = CalculateColumnWidths(ContentWidth - hReserve);
            int lx = x,
                ly = y;
            if (_pressedHeaderCol >= 0 && _pressedHeaderCol < Columns.Count)
            {
                var cell = HeaderCellRect(_pressedHeaderCol, hbw, hWidths);
                lx = x - cell.X;
                ly = y - cell.Y;
                for (Control? c = pressed; c is not null && c != Columns[_pressedHeaderCol].HeaderContent; c = c.Parent)
                {
                    lx -= c.X;
                    ly -= c.Y;
                }
            }
            bool stillOver = (y >= hbw && y <= hbw + HeaderHeight) && ColumnFromX(x, hbw, hWidths) == _pressedHeaderCol;
            pressed.IsPressed = false;
            pressed.OnMouseUp(MouseButton.Left, lx, ly);
            if (stillOver)
                pressed.OnClick(); // CheckBox.OnClick toggles + raises CheckedChanged
            _pressedHeaderControl = null;
            _pressedHeaderCol = -1;
            Invalidate();
            return;
        }

        if (_pressedCellControl is { } pressedCell && _pressedCellHost is { } pressedHost)
        {
            int cbw = BorderWidth;
            int cReserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
            var cWidths = CalculateColumnWidths(ContentWidth - cReserve);
            var (lx, ly) = CellControlLocal(pressedCell, pressedHost, _pressedCellRow, _pressedCellCol, x, y);
            bool stillOver = RowFromY(y, cbw) == _pressedCellRow && ColumnFromX(x, cbw, cWidths) == _pressedCellCol;
            pressedCell.IsPressed = false;
            pressedCell.OnMouseUp(MouseButton.Left, lx, ly);
            if (stillOver)
                pressedCell.OnClick(); // e.g. Button → Command, CheckBox → toggle + CheckedChanged
            ClearPressedCellControl();
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture(); // release the grid's drag capture
            Invalidate();
            return;
        }

        if (_scrollbar.IsDragging)
        {
            _scrollbar.EndDrag();
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            Invalidate();
        }
    }

    internal void RouteLeftReleaseForTest(int x, int y) => OnMouseUp(MouseButton.Left, x, y);

    // ── Keyboard interaction ──

    protected internal override bool OnKeyDown(int keyCode)
    {
        bool ctrl = InputState.IsKeyDown(0x11); // VK_CONTROL
        bool shift = InputState.IsKeyDown(0x10); // VK_SHIFT
        return HandleKeyDown(keyCode, ctrl, shift);
    }

    /// <summary>
    /// Explicit-modifier core (the Chart/Slider seam pattern — <c>GetKeyState</c> reads the real
    /// keyboard, which is non-deterministic headlessly, so it lives only in the thin override above).
    /// </summary>
    internal bool HandleKeyDown(int keyCode, bool ctrl, bool shift)
    {
        base.OnKeyDown(keyCode);

        if (_isBusy)
            return false; // §6 Busy row: input ignored — focus stays for when the rows return

        if (_editing)
            // The hosted editor's native EDIT — the Text editor's own, or the Number editor's inner
            // field — has OS focus and handles its own keys (Up/Down stepping included).
            return false;

        if (_comboOpen)
        {
            HandleComboKey(keyCode); // the open combo overlay owns every key while it's up
            return true;
        }

        if (_dateOpen)
        {
            HandleDateKey(keyCode); // the open date overlay owns every key while it's up
            return true;
        }

        int count = _itemsSource?.Count ?? 0;
        if (count == 0)
            return false;

        // D-7 header-focus mode (data.md:84): while the keyboard focus sits in the header row,
        // Left/Right pick a column, Enter/Space cycle sort, Down returns to rows. Any key the
        // mode doesn't own drops it first and then processes normally.
        if (_headerFocusCol >= 0)
        {
            if (HandleHeaderFocusKey(keyCode))
                return true;
            ExitHeaderFocus();
        }

        // Columns is a public List the caller may mutate at any time; a focus index captured
        // before a column was removed would index out of range below.
        ClampFocusToColumns();

        switch (keyCode)
        {
            case 0x71: // VK_F2
            case 0x0D: // VK_RETURN — begin editing the focused editable cell
                if (_focusRow >= 0 && _focusCol >= 0 && CanEditColumn(Columns[_focusCol]))
                {
                    BeginEdit(_focusRow, _focusCol);
                    return true;
                }
                return false;

            case 0x20: // VK_SPACE — toggle a focused checked-set or checkbox cell (no-op for other kinds)
                if (_focusRow >= 0 && _focusCol >= 0 && Columns[_focusCol].IsSelectionColumn)
                {
                    ToggleRowCheck(SourceIndex(_focusRow));
                    return true;
                }
                if (
                    _focusRow >= 0
                    && _focusCol >= 0
                    && Columns[_focusCol].Editor == EditorKind.Checkbox
                    && CanEditColumn(Columns[_focusCol])
                )
                {
                    BeginEdit(_focusRow, _focusCol);
                    return true;
                }
                return false;

            case 0x25: // VK_LEFT
                MoveFocus(0, -1, shift);
                return true;

            case 0x27: // VK_RIGHT
                MoveFocus(0, 1, shift);
                return true;

            case 0x28: // VK_DOWN
                MoveFocus(1, 0, shift);
                return true;

            case 0x26: // VK_UP — Ctrl+Up moves focus into the header row (data.md:84)
                if (ctrl)
                {
                    EnterHeaderFocus();
                    return true;
                }
                MoveFocus(-1, 0, shift);
                return true;

            case 0x21: // VK_PRIOR — PageUp jumps a viewport of rows (data.md:81)
            case 0x22: // VK_NEXT — PageDown
            {
                int page = Math.Max(1, DataAreaHeight / Math.Max(RowHeight, 1));
                MoveFocus(keyCode == 0x21 ? -page : page, 0, shift);
                return true;
            }

            case 0x41 when ctrl: // Ctrl+A — select all (data.md:82); Multiple selection mode only
                return SelectAllUnits();

            case 0x24: // VK_HOME — first column of the row (Ctrl+Home → first row)
            {
                int r = _focusRow >= 0 ? _focusRow : 0;
                int c = _focusCol >= 0 ? _focusCol : 0;
                SetFocusedCell(ctrl ? 0 : r, ctrl ? c : 0);
                ApplySelection(_focusRow, _focusCol, ctrl: false, shift: shift);
                return true;
            }

            case 0x23: // VK_END — last column of the row (Ctrl+End → last row)
            {
                int r = _focusRow >= 0 ? _focusRow : 0;
                int c = _focusCol >= 0 ? _focusCol : 0;
                SetFocusedCell(ctrl ? count - 1 : r, ctrl ? c : Columns.Count - 1);
                ApplySelection(_focusRow, _focusCol, ctrl: false, shift: shift);
                return true;
            }

            // Ctrl+Tab is no grid key (data.md); it bubbles on, so an enclosing TabControl cycles.
            // VK_TAB — advance to next/prev editable cell (Shift reverses)
            case 0x09 when !ctrl && HasAnyEditableColumn():
                TabToNextEditable(forward: !shift);
                return true;
        }
        return false;
    }

    /// <summary>
    /// The one sort entry point for both input modalities (D-7): header click and header-focus
    /// Enter/Space cycle ascending → descending → none through the same indicator animation and
    /// <see cref="ApplySort"/>/<see cref="SortChanged"/> path.
    /// </summary>
    private void CycleSort(int col)
    {
        if (!IsSortable || col < 0 || col >= Columns.Count)
            return;
        var column = Columns[col];
        if (!column.Sortable)
            return;

        foreach (var c in Columns)
        {
            if (c != column)
                c.SortDirection = null;
        }

        var previous = column.SortDirection;
        column.SortDirection = previous switch
        {
            null => Controls.SortDirection.Ascending,
            Controls.SortDirection.Ascending => Controls.SortDirection.Descending,
            Controls.SortDirection.Descending => null,
            _ => null,
        };

        CancelEditForLifecycle();
        BeginSortAnimation(col, column.SortDirection);
        ApplySort(column, column.SortDirection);
        Invalidate();
        SortChanged?.Invoke(column, column.SortDirection);
    }

    // ── D-7 header-focus mode ──

    private void EnterHeaderFocus()
    {
        if (Columns.Count == 0)
            return;
        _headerFocusCol = Math.Clamp(_focusCol, 0, Columns.Count - 1);
        Invalidate();
    }

    private void ExitHeaderFocus()
    {
        if (_headerFocusCol < 0)
            return;
        _headerFocusCol = -1;
        Invalidate();
    }

    private bool HandleHeaderFocusKey(int keyCode)
    {
        switch (keyCode)
        {
            case 0x25: // VK_LEFT — pick the previous column
                _headerFocusCol = Math.Max(0, _headerFocusCol - 1);
                Invalidate();
                return true;

            case 0x27: // VK_RIGHT — pick the next column
                _headerFocusCol = Math.Min(Columns.Count - 1, _headerFocusCol + 1);
                Invalidate();
                return true;

            case 0x26: // VK_UP — already in the header row; swallowed so focus can't fall out the top
                return true;

            case 0x28: // VK_DOWN — returns to rows (data.md:85), landing in the picked column
            {
                int col = _headerFocusCol;
                ExitHeaderFocus();
                SetFocusedCell(_focusRow >= 0 ? _focusRow : 0, col);
                return true;
            }

            case 0x0D: // VK_RETURN — cycle sort ascending → descending → none (data.md:85)
            case 0x20: // VK_SPACE
                CycleSort(_headerFocusCol);
                return true;

            case 0x1B: // VK_ESCAPE — leave the mode in place; swallowed so it can't also dismiss an ancestor overlay
                ExitHeaderFocus();
                return true;

            default:
                return false;
        }
    }

    // A row asked for before the grid had a data area, scrolled to on the first paint that has one.
    private int _pendingScroll = -1;

    // An offset set before the grid had a scroll range, applied (clamped) on the first paint that has a data area.
    private int _pendingOffset = -1;

    /// <summary>
    /// The vertical scroll offset in pixels. Setting it jumps there without animation, clamped to the scroll range; set
    /// before the grid has a layout, or while it is hidden (its last arranged size is stale then), the value is kept and
    /// applied, clamped, on the first paint that has one. Of a waiting offset and a row waiting for
    /// <see cref="ScrollIntoView"/>, the one asked for last wins, and a new <see cref="ItemsSource"/> drops both.
    /// </summary>
    public int VerticalOffset
    {
        get => _scroller.Offset;
        set
        {
            _pendingScroll = -1;
            if (Height <= 0 || DataAreaHeight <= 0 || MaxScroll == 0 || !IsVisibleInTree)
            {
                _pendingOffset = Math.Max(0, value);
            }
            else
            {
                _pendingOffset = -1;
                _scroller.SnapTo(Math.Clamp(value, 0, MaxScroll));
            }
            Invalidate();
            NotifyRealisedRows();
        }
    }

    /// <summary>Scroll so row <paramref name="index"/> is fully in view; a row already visible leaves the scroll
    /// alone. Asked before the grid has a height, or while it is hidden, it waits for the first paint that has one.</summary>
    public void ScrollIntoView(int index)
    {
        _pendingOffset = -1;
        if (DataAreaHeight <= 0 || Height <= 0 || !IsVisibleInTree)
        {
            _pendingScroll = index;
            return;
        }
        _pendingScroll = -1;
        EnsureVisible(index);
    }

    private void EnsureVisible(int index)
    {
        if (index < 0 || Height <= 0)
            return;

        int dataAreaH = DataAreaHeight;
        if (dataAreaH <= 0)
            return;

        int itemTop = index * RowHeight;
        int itemBottom = itemTop + RowHeight;
        int maxScroll = MaxScroll;

        if (itemTop < _scroller.Offset)
            _scroller.SnapTo(Math.Clamp(itemTop, 0, maxScroll));
        else if (itemBottom > _scroller.Offset + dataAreaH)
            _scroller.SnapTo(Math.Clamp(itemBottom - dataAreaH, 0, maxScroll));
    }

    // ── UI Automation ──

    private object? _automationSource;
    private DataGridColumn[] _automationColumns = [];
    private int _automationGeneration;

    internal override ControlElementProvider CreateAutomationProvider() => new DataGridElementProvider(this);

    internal int AutomationRowCount => RowCount;

    internal bool AutomationCanScroll => MaxScroll > 0;

    internal double AutomationScrollPercent =>
        MaxScroll > 0 ? _scroller.Offset * 100.0 / MaxScroll : UiaProviderIds.ScrollPatternNoScroll;

    internal double AutomationViewPercent => ContentHeight > 0 ? Math.Min(100.0, DataAreaHeight * 100.0 / ContentHeight) : 100;

    /// <summary>Moves by a <c>ScrollAmount</c>: a row for a small step, the visible rows for a large one.</summary>
    internal void ScrollFromAutomation(int amount)
    {
        int step = amount switch
        {
            UiaProviderIds.ScrollLargeDecrement => -DataAreaHeight,
            UiaProviderIds.ScrollSmallDecrement => -RowHeight,
            UiaProviderIds.ScrollLargeIncrement => DataAreaHeight,
            UiaProviderIds.ScrollSmallIncrement => RowHeight,
            _ => 0,
        };
        if (step != 0)
            VerticalOffset = _scroller.Offset + step;
    }

    internal void SetScrollPercentFromAutomation(double percent) => VerticalOffset = (int)Math.Round(MaxScroll * percent / 100);

    /// <summary>Scrolls display row <paramref name="displayRow"/> into view at once, so its parts are listed.</summary>
    internal void ScrollIntoViewFromAutomation(int displayRow)
    {
        ScrollIntoView(displayRow);
        Invalidate();
        NotifyRealisedRows();
    }

    private (int First, int Last) _automationRealised = (-1, -1);

    /// <summary>Raises a structure change when the realised rows differ from the last ones reported. Paint calls it,
    /// so every way of scrolling is covered; the setters that scroll call it too, for a grid that is not painting.</summary>
    private void NotifyRealisedRows()
    {
        var realised =
            _itemsSource is { Count: > 0 } items && !_isBusy && DataAreaHeight > 0
                ? RowWindow.Compute(_scroller.Offset, DataAreaHeight, RowHeight, items.Count)
                : (-1, -1);
        if (realised == _automationRealised)
            return;
        _automationRealised = realised;
        AutomationEvents.ChildrenChanged(this);
    }

    /// <summary>
    /// The header, one HeaderItem per column, then one DataItem per realised row (the rows a paint would draw), each
    /// with one cell per column. Rows are keyed by source index, so a row keeps its element across a sort; a new
    /// <see cref="ItemsSource"/> or column set takes a new generation in every key. Keys hold 20 bits of row and 6 of
    /// column, so in a grid past a million rows or 64 columns two parts can share a key.
    /// </summary>
    IReadOnlyList<AutomationFragment> IAutomationFragmentSource.GetAutomationFragments()
    {
        if (!ReferenceEquals(_automationSource, _itemsSource) || !Columns.SequenceEqual(_automationColumns))
        {
            _automationGeneration++;
            _automationSource = _itemsSource;
            _automationColumns = [.. Columns];
        }
        int generation = _automationGeneration & 0x1FF;
        int HeaderKey(int column) => (generation << 20) | (column & 0xFFFFF);
        int RowKey(int source) => (1 << 29) | (generation << 20) | (source & 0xFFFFF);
        int CellKey(int source, int column) =>
            (2 << 29) | ((generation & 0x7) << 26) | ((column & 0x3F) << 20) | (source & 0xFFFFF);

        var box = LocalContentBox();
        int reserve = ContentHeight > DataAreaHeight ? ScrollbarPainter.StripWidth : 0;
        var widths = CalculateColumnWidths(box.Width - reserve);
        int columns = Math.Min(Columns.Count, widths.Length);
        var lefts = new int[columns];
        for (int c = 0, x = box.X; c < columns; x += widths[c], c++)
            lefts[c] = x;

        var fragments = new List<AutomationFragment>();
        int headerKey = HeaderKey(0xFFFFF);
        fragments.Add(
            new AutomationFragment(
                headerKey,
                UiaProviderIds.HeaderControlType,
                "",
                new Layout.Rectangle(box.X, box.Y, box.Width, HeaderHeight),
                AutomationPatterns.None,
                Invoke: null,
                IsSelected: null,
                Select: null
            )
        );
        for (int c = 0; c < columns; c++)
            fragments.Add(
                new AutomationFragment(
                    HeaderKey(c),
                    UiaProviderIds.HeaderItemControlType,
                    Columns[c].IsSelectionColumn ? "Select" : Columns[c].Header,
                    new Layout.Rectangle(lefts[c], box.Y, widths[c], HeaderHeight),
                    AutomationPatterns.None,
                    Invoke: null,
                    IsSelected: null,
                    Select: null,
                    GridColumn: c,
                    ParentKey: headerKey
                )
            );

        int dataTop = box.Y + HeaderHeight;
        int dataHeight = DataAreaHeight;
        if (_itemsSource is null || _itemsSource.Count == 0 || _isBusy || dataHeight <= 0)
            return fragments;

        bool rowSelection = SelectionUnit == DataGridSelectionUnit.Row;
        var (first, last) = RowWindow.Compute(_scroller.Offset, dataHeight, RowHeight, _itemsSource.Count);
        for (int i = first; i <= last && i < _itemsSource.Count; i++)
        {
            int displayRow = i;
            int source = SourceIndex(i);
            var item = _itemsSource[source];
            int rowY = dataTop + i * RowHeight - _scroller.Offset;
            int top = Math.Max(rowY, dataTop);
            int height = Math.Min(rowY + RowHeight, dataTop + dataHeight) - top;
            if (height <= 0)
                continue;
            int rowKey = RowKey(source);
            fragments.Add(
                new AutomationFragment(
                    rowKey,
                    UiaProviderIds.DataItemControlType,
                    RowName(item),
                    new Layout.Rectangle(box.X, top, box.Width - reserve, height),
                    AutomationPatterns.ScrollItem | (rowSelection ? AutomationPatterns.SelectionItem : AutomationPatterns.None),
                    Invoke: null,
                    IsSelected: rowSelection ? () => IsRowSelected(source) : null,
                    Select: rowSelection ? () => SelectRows(source) : null,
                    ScrollIntoView: () => ScrollIntoViewFromAutomation(displayRow)
                )
            );
            for (int c = 0; c < columns; c++)
            {
                var column = Columns[c];
                bool check = column.IsSelectionColumn;
                fragments.Add(
                    new AutomationFragment(
                        CellKey(source, c),
                        check ? UiaProviderIds.CheckBoxControlType : UiaProviderIds.TextControlType,
                        check ? "Select"
                            : item is null ? ""
                            : column.ValueGetter?.Invoke(item) ?? "",
                        new Layout.Rectangle(lefts[c], top, widths[c], height),
                        AutomationPatterns.GridItem
                            | AutomationPatterns.TableItem
                            | (check ? AutomationPatterns.Toggle : AutomationPatterns.None),
                        Invoke: null,
                        IsSelected: null,
                        Select: null,
                        IsToggled: check ? () => IsChecked(source) : null,
                        Toggle: check ? () => ToggleRowCheck(source) : null,
                        GridRow: displayRow,
                        GridColumn: c,
                        ParentKey: rowKey
                    )
                );
            }
        }
        return fragments;
    }

    // A row reads as its first text column, the way the grid's own first column names it to a sighted user.
    private string RowName(object? item)
    {
        if (item is null)
            return "";
        foreach (var column in Columns)
            if (!column.IsSelectionColumn && column.ValueGetter is { } get)
                return get(item);
        return item.ToString() ?? "";
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        Invalidate();
    }

    // ── Focus ──

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        CommitEditOnFocusLoss();
        ExitHeaderFocus();
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    // ── Layout ──

    public override Size MeasureOverride(Size available)
    {
        int count = _itemsSource?.Count ?? 0;
        int defaultRows = Math.Min(count, 8);
        var h = HasExplicitHeight ? AuthoredHeight : HeaderHeight + Math.Max(defaultRows * RowHeight, RowHeight * 3) + 2;
        var w = HasExplicitWidth ? AuthoredWidth : Math.Min(400, available.Width);
        if (Columns.Any(column => column.MinHeaderChars > 0))
        {
            int reserve = ContentHeight > h - HeaderHeight - BorderWidth * 2 ? ScrollbarPainter.StripWidth : 0;
            w = Math.Max(w, ColumnsExtent + reserve + BorderWidth * 2);
        }
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
        foreach (var control in _attachedHeaderControls)
            ContainerControl.RefreshThemeTree(control);
        foreach (var byItem in _cellControls.Values)
        foreach (var control in byItem.Values)
            ContainerControl.RefreshThemeTree(control);
    }

    private void ClampFocusToColumns()
    {
        if (Columns.Count == 0)
        {
            _focusRow = _focusCol = -1;
            return;
        }

        if (_focusCol >= Columns.Count)
            _focusCol = Columns.Count - 1;
    }
}
