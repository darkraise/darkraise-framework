namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public record struct ListBoxItemContext
{
    public int Index { get; init; }
    public string Text { get; init; }
    public Layout.Rectangle Bounds { get; init; }
    public bool IsSelected { get; init; }
    public bool IsHovered { get; init; }
    public ThemeTokens Tokens { get; init; }

    // Null when the row belongs to something that is not a ListBox — ComboBox's dropdown reuses
    // this context for its own rows, and it has no action regions to register.
    internal ListBox? Owner { get; init; }

    /// <summary>
    /// The row's resolved foreground color. Selected rows paint the translucent <c>SelectionFill</c>
    /// tint rather than a solid on-color fill (design-system.md §3.6, selection.md's ListBox recipe),
    /// so this is <see cref="ThemeTokens.Foreground"/> regardless of <see cref="IsSelected"/> — item
    /// templates should read it instead of branching on selection themselves.
    /// </summary>
    public Color Foreground => Tokens.Foreground;

    /// <summary>
    /// Register a clickable action region within this item.
    /// When clicked, <see cref="ListBox.ItemAction"/> fires with the actionId.
    /// </summary>
    public void AddAction(string actionId, float x, float y, float w, float h) =>
        Owner?.RegisterAction(Index, actionId, x, y, w, h);

    /// <summary>Draw an icon at the given position using theme stroke style. <paramref name="strokeWidth"/>
    /// is in the glyph's own 24-unit grid, not device pixels, and scales down with
    /// <paramref name="size"/> — see <see cref="IconPainter.Stroke"/>.</summary>
    public void DrawIcon(
        IDrawingContext ctx,
        IconKind kind,
        float x,
        float y,
        float size,
        float strokeWidth = IconPainter.DefaultStrokeWidth
    ) => DrawIcon(ctx, kind, x, y, size, Foreground, strokeWidth);

    /// <summary>Draw an icon at the given position with explicit color.</summary>
    public static void DrawIcon(
        IDrawingContext ctx,
        IconKind kind,
        float x,
        float y,
        float size,
        Color color,
        float strokeWidth = IconPainter.DefaultStrokeWidth
    )
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;

        var scale = size / 24f;
        var state = ctx.SaveState();
        ctx.Translate(x, y);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(
            path,
            color,
            strokeWidth * scale,
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound
        );

        ctx.RestoreState(state);
    }
}

public partial class ListBox : Control, IScrollable, IFrameTickable
{
    internal override bool AllowsPaintCulling => false;

    public ListBox()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<string> _items = [];
    private readonly HashSet<int> _selectedIndices = [];
    private readonly MenuTypeAhead _typeAhead = new();

    // The Shift-range anchor for Multiple mode — the last index targeted by a plain or Ctrl click
    // (mirrors TreeView.Selection's _anchor). -1 means "no anchor yet", so a Shift-click with nothing
    // to range from falls back to a plain replace.
    private int _selectionAnchor = -1;
    private readonly List<(float X, float Y, float W, float H, int Index, string ActionId)> _actionAreas = [];
    private int _selectedIndex = -1;
    private int _hoveredIndex = -1;

    // Set when a WHEEL scroll starts (not a scrollbar drag) and consumed once on the animating→settled
    // edge in OnFrameTick, where the eased content has finished moving under a possibly-stationary
    // cursor — that is when the resting hover must re-evaluate at the pointer (§M #7/#29).
    private bool _pendingHoverRefresh;
    private readonly SmoothScroller _scroller = new();
    private int _itemHeight;
    private bool _suppressClick;
    private readonly ScrollbarPainter _scrollbar = new();
    private Layout.Rectangle _scrollbarTrack;

    // Realized hosted item controls, keyed by row INDEX (not value — Items is a List<string> that
    // allows duplicates, so value keying would collide). The list owns disposal; the slot owns only
    // the centering/coordinate machinery. Bounded to the visible window, pruned on paint.
    private readonly Dictionary<int, Control> _itemControls = [];
    private readonly HostedControlSlot _itemSlot = new();
    private Control? _pressedItemControl; // deepest hit target within the pressed row's control subtree
    private Control? _pressedItemHost; // the row-level control (== _pressedItemControl for a leaf)
    private int _pressedItemIndex = -1;

    public List<string> Items => _items;
    public HashSet<int> SelectedIndices => _selectedIndices;

    /// <summary>
    /// Typing jumps to the next row whose text starts with what was typed, a repeated letter cycling
    /// through its rows. Off by default: a list whose rows host their own controls, or whose text is
    /// not what the row shows, has nothing sensible to match against.
    /// </summary>
    public bool TypeAhead { get; set; }

    /// <summary>
    /// Call after mutating <see cref="Items"/>, the way <see cref="TreeView.RefreshNodes"/> is called
    /// after mutating its nodes. <see cref="Items"/> is a plain list that raises nothing, so a bare
    /// <c>Invalidate()</c> only repaints the bounds the list already has: the taller (or shorter)
    /// content this list now reports from <see cref="MeasureOverride"/> never reaches the host, which
    /// commonly measured it while it was still empty and would otherwise never measure it again.
    /// </summary>
    public void RefreshItems()
    {
        ScrollClampToRange();
        RequestHostLayout();
        Invalidate();
        SyncRowTooltip();
    }

    internal int MaxScrollForTest => MaxScroll;
    internal int ScrollOffsetForTest => _scroller.Offset;
    internal bool IsScrollAnimatingForTest => _scroller.IsAnimating;
    internal int HoveredIndexForTest => _hoveredIndex;
    internal int RealizedItemControlCountForTest => _itemControls.Count;
    internal Layout.Rectangle ScrollbarTrackForTest => _scrollbarTrack;

    internal void SnapScrollForTest(int offset) => ScrollSnapTo(offset);

    internal void ItemActivatedForTest(int index) => ItemActivated?.Invoke(index);

    public ListSelectionMode SelectionMode { get; set; } = ListSelectionMode.One;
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

    private bool _showBorder = true;

    /// <summary>
    /// When true, a single click on an item raises <see cref="ItemActivated"/> (in addition to
    /// the usual double-click / Enter). Suits dropdown-style lists where one click should commit
    /// and dismiss. Single-selection only. Defaults to false.
    /// </summary>
    public bool ActivateOnClick { get; set; }

    /// <summary>
    /// Custom item height. 0 = use the theme default: <see cref="ThemeTokens.ListRowHeight"/> when
    /// <see cref="UseListRowHeight"/> is set, else <see cref="ThemeTokens.ControlHeight"/>.
    /// </summary>
    public int ItemHeight
    {
        get =>
            _itemHeight > 0 ? _itemHeight
            : UseListRowHeight ? Tokens.ListRowHeight
            : Tokens.ControlHeight;
        set => _itemHeight = value;
    }

    /// <summary>Rows without an explicit <see cref="ItemHeight"/> follow the theme's list row height. Defaults to false.</summary>
    public bool UseListRowHeight { get; set; }

    /// <summary>
    /// False for a row the pointer should not light up, such as a group header: it gets no hover fill and no hand
    /// cursor, and a click on it neither selects nor activates it. The keyboard can still select it, which stays the
    /// host's to refuse. Null (the default) hovers every row.
    /// </summary>
    public Func<int, bool>? IsItemHoverable { get; set; }

    /// <summary>
    /// Rows drawn without an <see cref="ItemTemplate"/> or hosted control end a text too long for the row with an
    /// ellipsis instead of cutting it at the row's edge. Defaults to false.
    /// </summary>
    public bool TrimItemText { get; set; }

    /// <summary>
    /// Custom item renderer. When set, replaces the default text rendering.
    /// The ListBox still draws the selection/hover background.
    /// </summary>
    public Action<IDrawingContext, ListBoxItemContext>? ItemTemplate { get; set; }

    /// <summary>
    /// A factory that builds the live control hosted in each row — called with the row INDEX, one
    /// instance per visible row, built lazily on first paint and owned by the list (it disposes them
    /// when the row scrolls out of view, its index leaves the item set, or the list is disposed). The
    /// list renders the control through the full box-model pipeline and routes mouse input to it, so
    /// the consumer writes no paint code and may host any built-in control (a <c>Button</c>,
    /// <c>Badge</c>, <c>ProgressBar</c>, <c>CheckBox</c>, or a composite). Takes precedence over
    /// <see cref="ItemTemplate"/> and the default text for a row when set. Because it realizes one
    /// control per visible row (bounded to the paint window, not the whole item set), it suits bounded
    /// row counts; for very large datasets prefer <see cref="ItemTemplate"/> (paint-only, no per-row
    /// instances). Keyed by index rather than value because <see cref="Items"/> allows duplicates.
    /// </summary>
    public Func<int, Control>? ItemControl { get; set; }

    /// <summary>
    /// An inline editor a consumer has opened over one of this list's rows (the file dialog's
    /// new-folder row). The list only paints it — the consumer owns the editor's lifetime, its
    /// commit/cancel semantics, and the <see cref="RowContentRect"/> it was opened over.
    /// </summary>
    internal InlineEditorHost? RowEditor { get; set; }

    /// <summary>Test seam: releases forwarded into the open <see cref="RowEditor"/>. The forwarded call's
    /// only real effect is clearing the field's private drag state, so the forwarding itself is the only
    /// honest observable.</summary>
    internal int RowEditorReleasesForTest { get; private set; }

    /// <summary>Fires when a registered action region within an item is clicked.</summary>
    public event Action<int, string>? ItemAction;

    internal void RegisterAction(int index, string actionId, float x, float y, float w, float h) =>
        _actionAreas.Add((x, y, w, h, index, actionId));

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            var clamped = value < 0 || value >= _items.Count ? -1 : value;
            // Always tracked, even on a same-value reassignment: a caller resetting the selection by
            // reassigning the same clamped value (e.g. a listing rebuild setting SelectedIndex = -1
            // twice) must not leave a stale anchor for the next Shift-click to range from.
            _selectionAnchor = clamped;
            if (_selectedIndex == clamped)
                return;
            _selectedIndex = clamped;

            if (SelectionMode == ListSelectionMode.One)
            {
                _selectedIndices.Clear();
                if (clamped >= 0)
                    _selectedIndices.Add(clamped);
            }

            Invalidate();
            SelectionChanged?.Invoke(_selectedIndex);
            // Its rows are no elements of UI Automation, and the focus stays on the list.
            if (IsFocused)
                Announce(SelectedItem ?? "", interrupts: true);
        }
    }

    public string? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

    /// <summary>Give this list keyboard focus.</summary>
    public void Focus() => (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(this, focusVisible: true);

    /// <summary>Reset the vertical scroll to the top (e.g. after replacing the item set).</summary>
    public void ScrollToTop()
    {
        if (_scroller.Offset != 0)
        {
            ScrollSnapTo(0);
            Invalidate();
        }
    }

    /// <summary>
    /// Scroll so the current selection is within the visible window. Works as soon as
    /// <see cref="Control.Height"/> is known (set it explicitly to scroll before the first layout),
    /// e.g. opening a dropdown positioned on the selected value.
    /// </summary>
    public void ScrollToSelected() => EnsureVisible(_selectedIndex);

    public event Action<int>? SelectionChanged;

    /// <summary>Fires when an item is activated (double-clicked, or Enter on the selected item).</summary>
    public event Action<int>? ItemActivated;

    /// <summary>
    /// The hovered row changed: the new index, or -1 when no row is hovered — the pointer left the
    /// control, moved past the last row, or moved onto the scrollbar.
    ///
    /// <para>
    /// Raised from the one place that already computes this, so a consumer's idea of the hovered row
    /// can never disagree with the one being painted. Published because the value cannot be recomputed
    /// from outside: the row arithmetic reads a private scroll offset and a private stride, so a
    /// derived class in another assembly would be correct only while the list is unscrolled.
    /// </para>
    /// </summary>
    public event Action<int>? HoveredIndexChanged;

    private bool _hasError;

    /// <summary>
    /// selection.md ListBox Invalid row: the container border turns <c>Destructive</c> (outranking
    /// the focus border) and the keyboard halo rings destructive. The message below renders in the
    /// wrapping <see cref="Field"/>, never inside the frame.
    /// </summary>
    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value)
                return;
            _hasError = value;
            InvalidateBoxStyle(animate: false); // error border/halo snaps, §6 Invalid row
        }
    }

    private bool _isBusy;

    /// <summary>
    /// selection.md ListBox Busy row: rows are replaced by STATIC skeleton rows, the container
    /// keeps its size and frame, focus is preserved, and input (selection keys, clicks, scroll)
    /// is ignored. <see cref="Control.Enabled"/> is untouched — busy is distinct from disabled.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            Invalidate(); // static skeletons — no FrameScheduler registration to manage
        }
    }

    private long _lastActivateTick;
    private int _lastActivateIndex = -1;

    protected override string GetWindowClassName() => "DarkraiseListBox";

    // ── Scroll metrics ──

    private int ItemStride => ItemHeight + 2;
    private int ContentHeight => RowsHeight(_items.Count);

    /// <summary>The height at which the list shows that many rows without a scroll bar.</summary>
    public int HeightForRows(int count) => InflateByBoxInsets(new Size(0, RowsHeight(count))).Height;

    private int RowsHeight(int count) => count * ItemStride - (count > 0 ? 2 : 0) + 4;

    private int ViewHeight => LocalContentBox().Height;
    private int MaxScroll => Math.Max(0, ContentHeight - ViewHeight);

    // ── Scroll funnel ──

    /// <summary>
    /// Raised whenever <see cref="RowContentRect"/> stops describing where the rows were last laid
    /// out. Two causes, both funnelled here: a SCROLL — every path routes through the four methods
    /// below, covering the wheel, the smooth-scroll animation, keyboard <see cref="EnsureVisible"/> /
    /// <see cref="ScrollToSelected"/>, <see cref="ScrollToTop"/>, the scrollbar steppers and drag, and
    /// the paint-time re-clamp — and a RESIZE, which moves the row rects too (fill width, scrollbar
    /// reserve, and which rows fit) without touching the scroll offset. A consumer holding a
    /// <see cref="RowEditor"/> is pinned to one rect and dismisses it here; a dismissal wired to a
    /// single cause would leave the editor floating over stale geometry.
    /// </summary>
    internal event Action? RowGeometryChanged;

    /// <summary>Wheel nudge. The eased offset only moves over the FOLLOWING frames, so the
    /// notification announces the accepted intent rather than an already-changed offset.</summary>
    private bool ScrollByWheel(int wheelPixels)
    {
        if (!_scroller.ScrollByPixels(wheelPixels, MaxScroll))
            return false;
        RowGeometryChanged?.Invoke();
        return true;
    }

    /// <summary>Un-eased jump (drag, keyboard, reset). Also cancels an in-flight ease, which is a
    /// move in itself, so an animating scroller is notified even when the sampled offset matches.</summary>
    private void ScrollSnapTo(int offset)
    {
        if (offset == _scroller.Offset && !_scroller.IsAnimating)
            return;
        _scroller.SnapTo(offset);
        RowGeometryChanged?.Invoke();
    }

    private bool ScrollTick(float deltaMs)
    {
        int before = _scroller.Offset;
        bool animating = _scroller.Tick(deltaMs, MaxScroll);
        if (_scroller.Offset != before)
            RowGeometryChanged?.Invoke();
        return animating;
    }

    private void ScrollClampToRange()
    {
        int before = _scroller.Offset;
        _scroller.ClampTo(MaxScroll);
        if (_scroller.Offset != before)
            RowGeometryChanged?.Invoke();
    }

    private (int W, int H) _notifiedSize = (-1, -1);

    /// <summary>
    /// The other half of <see cref="RowGeometryChanged"/>: a resize moves the row rects (fill width,
    /// scrollbar reserve, which rows fit) while leaving the scroll offset alone, so the scroll funnel
    /// cannot see it. Compared against the last notified size because layout re-arranges on every pass,
    /// and firing on an unchanged size would dismiss a row editor on the very next paint.
    /// </summary>
    private void NotifyIfResized()
    {
        if (_notifiedSize == (Width, Height))
            return;
        _notifiedSize = (Width, Height);
        RowGeometryChanged?.Invoke();
    }

    // ── IScrollable ──

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (_isBusy || horizontal || MaxScroll <= 0 || _scrollbar.IsDragging)
            return false;

        // Scaled in floating point, not integer-divided: a sub-detent delta (every precision
        // touchpad sends them) would floor to a zero-pixel step, and a zero step makes HandleScroll
        // report the wheel unconsumed, so the Window routes past this control instead of scrolling it.
        int scrollAmount = (int)((double)delta / NativeConstants.WHEEL_DELTA * 3 * 20);
        if (!ScrollByWheel(scrollAmount))
            return false;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        Invalidate();
        _pendingHoverRefresh = true;
        return true;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool animating = ScrollTick(deltaMs);
        Invalidate();
        if (animating)
            return;

        OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
        if (_pendingHoverRefresh)
        {
            _pendingHoverRefresh = false;
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.RefreshHoverAtCursor();
        }
    }

    // ── Box Model ──

    protected override BoxStyle ComputeBoxStyle()
    {
        // S-28 (selection.md ListBox anatomy): 1px Border, RadiusLg, NO fill of its own — the host
        // surface shows through (a Background fill punched a page-background hole into raised
        // hosts). The accent border is focus-VISIBLE only; the always-on-focus accent border is
        // the text-input recipe, not the list recipe.
        var border = ShowBorder
            ? _hasError
                ? Tokens.Destructive.Base
                : IsFocusVisible
                    ? Tokens.BorderFocus
                    : Tokens.Border
            : (Color?)null;
        return new BoxStyle
        {
            BorderColor = border,
            BorderWidth = border.HasValue ? 1f : 0f,
            Radius = new CornerRadius(ShowBorder ? Tokens.RadiusLg : 0),
            FocusRing = IsFocusVisible
                ? _hasError
                    ? FocusRing.ForColorSet(Tokens, Tokens.Destructive)
                    : FocusRing.Default(Tokens)
                : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        ScrollClampToRange();
        var w = contentArea.Width;
        var h = contentArea.Height;
        var itemHeight = ItemHeight;
        var padding = Tokens.SpacingSm + 2;
        var itemStride = ItemStride;

        // Clip item fills, custom templates, and the scrollbar to the inner
        // rounded rect so they can't square off the control's rounded corners.
        // Inner radius = RadiusLg - 1px border; 0 (plain rect) when borderless.
        float innerRadius = ShowBorder ? Math.Max(Tokens.RadiusLg - 1f, 0f) : 0f;
        var state = ctx.SaveState();
        ctx.SetClipRoundedRect(contentArea.X, contentArea.Y, w, h, new CornerRadius(innerRadius));
        _actionAreas.Clear();

        float topPad = 2f;
        float fillInset = 2f;
        float fillRadius = Tokens.RadiusSm;

        if (_isBusy)
        {
            // selection.md Busy row: rows replaced by STATIC skeleton rows (no pulse, no
            // FrameScheduler registration); the frame and footprint above are untouched.
            int skeletonRows = Math.Max(1, (int)((h - topPad) / itemStride));
            for (int i = 0; i < skeletonRows; i++)
            {
                float barH = Tokens.FontSizeSm; // a bar stands in for one line of item text
                float rowY = contentArea.Y + topPad + i * itemStride;
                float barY = rowY + (itemHeight - barH) / 2f;
                float barW = Math.Max(Tokens.SpacingLg, w - padding * 2 - Tokens.Cell);
                ctx.FillRoundedRect(contentArea.X + padding, barY, barW, barH, fillRadius, Tokens.Surface3);
            }
            ctx.RestoreState(state);
            SyncRowTooltip();
            return;
        }

        bool overflowing = ContentHeight > h;
        int reserve = overflowing ? ScrollbarPainter.StripWidth : 0;
        (int firstVisible, int lastVisible) = RowWindow.Compute(_scroller.Offset, h, itemStride, _items.Count);

        // Items has no change notification, so stale hosted controls are reaped here: any cached row
        // outside the visible window (or past the item count) is disposed, keeping the cache bounded.
        if (_itemControls.Count > 0)
            PruneItemControls(firstVisible, lastVisible);

        for (int i = firstVisible; i <= lastVisible && i < _items.Count; i++)
        {
            var itemY = contentArea.Y + topPad + i * itemStride - _scroller.Offset;
            var isSelected = _selectedIndices.Contains(i);
            var isHovered = i == _hoveredIndex;

            if (isHovered)
                ctx.FillRoundedRect(
                    contentArea.X + fillInset,
                    itemY,
                    w - fillInset * 2 - reserve,
                    itemHeight,
                    fillRadius,
                    // S-23: one visible step above the actual host (selection.md ListBox States,
                    // §3.1) — Surface1 on the page, Surface3 in an overlay popup. Painted first so
                    // a selected+hovered row shows the hover step BENEATH the selection fill.
                    Tokens.HoverStepFor(HostSurface)
                );
            if (isSelected)
                ctx.FillRoundedRect(
                    contentArea.X + fillInset,
                    itemY,
                    w - fillInset * 2 - reserve,
                    itemHeight,
                    fillRadius,
                    Tokens.SelectionFill
                );

            if (ItemControl is not null)
            {
                var hostedRect = HostedContentRect(i);
                _itemSlot.Render(ctx, GetOrCreateItemControl(i), hostedRect.X, hostedRect.Y, hostedRect.Width, hostedRect.Height);
            }
            else if (ItemTemplate is not null)
            {
                var itemContext = new ListBoxItemContext
                {
                    Index = i,
                    Text = _items[i],
                    Bounds = HostedContentRect(i),
                    IsSelected = isSelected,
                    IsHovered = isHovered,
                    Tokens = Tokens,
                    Owner = this,
                };
                ItemTemplate(ctx, itemContext);
            }
            else
            {
                ThemeRenderer.DrawText(
                    ctx,
                    _items[i],
                    Tokens.Foreground,
                    contentArea.X + padding,
                    itemY,
                    w - padding * 2 - reserve,
                    itemHeight,
                    Tokens.FontSizeMd,
                    Tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1,
                    trim: TrimItemText
                );
            }
        }

        // A consumer's inline row editor (the file dialog's new-folder row) draws above the rows and
        // below the scrollbar; the host renders from the same RowContentRect the rows were laid out
        // with, so the editor cannot land anywhere but on the row it was opened over.
        RowEditor?.Paint(ctx);

        if (overflowing)
        {
            _scrollbarTrack = new Layout.Rectangle(
                contentArea.X + w - ScrollbarPainter.StripWidth,
                contentArea.Y,
                ScrollbarPainter.StripWidth,
                h
            );
            _scrollbar.Paint(ctx, _scrollbarTrack, _scroller.Offset, ContentHeight, h, Tokens);
            if (_scrollbar.IsAnimating || _scroller.IsAnimating)
                Invalidate();
        }

        ctx.RestoreState(state);

        // A scroll, a resize or a change of the rows can put another row under a resting pointer.
        SyncRowTooltip();
    }

    internal void PaintContentForTest(IDrawingContext ctx, Layout.Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    // ── Mouse interaction ──

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        _suppressClick = false;
        base.OnMouseDown(button, x, y);
        // Here and not on Click, which a press on a hosted control or an action region never raises.
        _rowTooltip?.Dismiss();

        // A painted row editor has no visible HWND of its own, so its clicks arrive here rather than at
        // a native EDIT: a press inside the editor rect routes to the hosted editor instead of falling
        // through to the row paths, where InputRouter's post-dispatch click focus would land on the list,
        // blur the field, and commit-and-close the very session the click belongs to. Both buttons
        // forward — left places the caret, right opens the field's own cut/copy/paste menu — so this
        // sits ABOVE the left-only early return below.
        if (button is MouseButton.Left or MouseButton.Right && RowEditor is { IsOpen: true } openRowEditor)
        {
            var editorRect = openRowEditor.EditorRect;
            if (x >= editorRect.X && x < editorRect.Right && y >= editorRect.Y && y < editorRect.Bottom)
            {
                _suppressClick = true; // the editor owns the gesture — no row selection, no activation
                if (openRowEditor.HitTest(x, y) is { } editorHit)
                    editorHit.Target.OnMouseDown(button, editorHit.X, editorHit.Y);
                RefocusRowEditorField();
                return;
            }
        }

        // Row-editor forwarding above takes precedence, so a right press inside an open editor's rect
        // never reaches here — this only sees a right press elsewhere in the list. Busy rows ignore
        // selection/clicks/scroll (§6), and this branch is the first OnMouseDown path to mutate
        // selection state directly, so it needs its own busy check rather than inheriting one. The
        // scrollbar strip guard mirrors TreeView/DataGrid: without it, a right-click on the thumb that
        // happens to fall within a row's y-range would reselect and menu that row.
        if (button == MouseButton.Right)
        {
            if (_isBusy || InScrollbarStrip(x))
                return;

            // The rows are painted inside the content box, so a right press in the side Padding or the border lands
            // on no row, as the hover reads it, and the empty-area menu answers it.
            var box = LocalContentBox();
            int contextIndex = x >= box.X && x < box.X + box.Width ? ItemIndexAt(y) : -1;
            if (contextIndex >= 0)
            {
                // A right-click targets what it lands on, exactly like Explorer: an unselected row
                // becomes the selection so the menu's verbs act on what the user pointed at. A row
                // already part of a multi-selection keeps that selection, so a menu verb (Copy/Cut)
                // still acts on the whole group rather than collapsing it to one row.
                if (!_selectedIndices.Contains(contextIndex))
                {
                    ClearMultiSelection();
                    SelectedIndex = contextIndex;
                    if (SelectionMode == ListSelectionMode.Multiple)
                        _selectedIndices.Add(contextIndex);
                }
            }
            ShowContextMenu(contextIndex);
            return;
        }

        if (button != MouseButton.Left)
            return;

        if (_scrollbar.BeginDrag(_scrollbarTrack, x, y, _scroller.Offset, ContentHeight, ViewHeight) is int offset)
        {
            ScrollSnapTo(Math.Clamp(offset, 0, MaxScroll));
            _suppressClick = true;
            if (_scrollbar.IsDragging) // stepper clicks don't drag — capturing would leak
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            Invalidate();
            return;
        }

        if (ItemControl is not null && TryItemControlMouseDown(x, y))
            _suppressClick = true; // an interactive hosted control owns the click — no row selection
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        if (_pressedItemControl is { } dragTarget && _pressedItemHost is { } dragHost && _pressedItemIndex >= 0)
        {
            var (dlx, dly) = _itemSlot.Local(dragTarget, dragHost, HostedContentRect(_pressedItemIndex), x, y);
            dragTarget.OnMouseMove(dlx, dly);
            Invalidate();
            return;
        }

        if (_scrollbar.IsDragging)
        {
            ScrollSnapTo(Math.Clamp(_scrollbar.DragTo(_scrollbarTrack, x, y, ContentHeight, ViewHeight), 0, MaxScroll));
            Invalidate();
            return;
        }

        bool hoverChanged = MaxScroll > 0 ? _scrollbar.UpdateHover(_scrollbarTrack, x, y) : _scrollbar.ClearHover();
        if (hoverChanged)
            Invalidate();

        int newHovered = _scrollbar.IsHovered ? -1 : HoverableRowAt(x, y);

        Cursor =
            IsInsideRowEditor(x, y) ? CursorType.IBeam
            : newHovered != -1 ? CursorType.Hand
            : CursorType.Arrow;

        _pointer = Enabled ? new Point(x, y) : null; // a disabled control hears no leave
        SetHovered(newHovered);
        SyncRowTooltip();
    }

    /// <summary>The row the pointer hovers at a control-local point, or -1.</summary>
    private int HoverableRowAt(int x, int y)
    {
        // The rows are painted inside the content box, so the side Padding and the border hover no row; a click
        // selects the hovered row, so this is also what keeps a click there from selecting one.
        var box = LocalContentBox();
        int index = x >= box.X && x < box.X + box.Width ? ItemIndexAt(y) : -1;
        return index >= 0 && IsItemHoverable is { } hoverable && !hoverable(index) ? -1 : index;
    }

    /// <summary>True when an editor is open and (x, y) falls inside it — the pointer is over the
    /// row editor's text field, not over the row beneath it.</summary>
    private bool IsInsideRowEditor(int x, int y)
    {
        if (RowEditor is not { IsOpen: true } openRowEditor)
            return false;
        var rect = openRowEditor.EditorRect;
        return x >= rect.X && x < rect.Right && y >= rect.Y && y < rect.Bottom;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        Cursor = CursorType.Arrow;
        if (_scrollbar.ClearHover())
            Invalidate();
        _pointer = null;
        SetHovered(-1);
        SyncRowTooltip();
    }

    /// <summary>The one place <see cref="_hoveredIndex"/> is assigned, so <see cref="HoveredIndexChanged"/>
    /// can never fire without the field it describes actually changing to match.</summary>
    private void SetHovered(int index)
    {
        if (index == _hoveredIndex)
            return;

        _hoveredIndex = index;
        HoveredIndexChanged?.Invoke(index);
        Invalidate();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;

        // Balance a press forwarded to the painted row editor (see OnMouseDown) so the field's
        // drag-selection state releases. The bounds test is explicit and byte-identical to the press
        // path's: HostedControlSlot.HitTest ends in `?? host` so it structurally never misses, and
        // InlineEditorHost.HitTest returns null only while the host is closed — leaning on the hit alone
        // would forward EVERY left release during an edit, wherever it landed. A pressed hosted row
        // control and a scrollbar drag keep their own release paths below; those presses never started
        // inside the editor.
        if (RowEditor is { IsOpen: true } openRowEditor && _pressedItemControl is null && !_scrollbar.IsDragging)
        {
            var editorRect = openRowEditor.EditorRect;
            if (x >= editorRect.X && x < editorRect.Right && y >= editorRect.Y && y < editorRect.Bottom)
            {
                if (openRowEditor.HitTest(x, y) is { } editorHit)
                {
                    RowEditorReleasesForTest++;
                    editorHit.Target.OnMouseUp(MouseButton.Left, editorHit.X, editorHit.Y);
                }
                return;
            }
        }

        if (_scrollbar.IsDragging)
        {
            _scrollbar.EndDrag();
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            Invalidate();
            return;
        }

        if (_pressedItemControl is { } pressed && _pressedItemHost is { } host && _pressedItemIndex >= 0)
        {
            var content = HostedContentRect(_pressedItemIndex);
            var (lx, ly) = _itemSlot.Local(pressed, host, content, x, y);
            bool stillOver = ItemIndexAt(y) == _pressedItemIndex && x >= content.X && x < content.X + content.Width;
            pressed.IsPressed = false;
            pressed.OnMouseUp(MouseButton.Left, lx, ly);
            if (stillOver)
                pressed.OnClick(); // e.g. Button → Command, CheckBox → toggle + CheckedChanged
            _pressedItemControl = null;
            _pressedItemHost = null;
            _pressedItemIndex = -1;
            _suppressClick = true;
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            Invalidate();
            return;
        }

        foreach (var (ax, ay, aw, ah, index, actionId) in _actionAreas)
        {
            if (x >= ax && x < ax + aw && y >= ay && y < ay + ah)
            {
                _suppressClick = true;
                ItemAction?.Invoke(index, actionId);
                return;
            }
        }
    }

    protected internal override void OnClick() => ClickRow(ControlIsDown(), ShiftIsDown());

    /// <summary>
    /// The click path with its Ctrl/Shift state SUPPLIED rather than read from the Win32 key-state
    /// table — the seam <see cref="TreeView.PressNode"/> carries, for the same reason.
    ///
    /// <para>
    /// <see cref="SelectFromClickForTest"/> already takes explicit modifiers, but it enters past the
    /// busy-row guard, the hover resolution and the double-click accounting, so a test that needs a real
    /// click (<c>ListBoxActivateTests</c> drives <c>OnMouseMove</c> then <c>OnClick</c>) could not use
    /// it and inherited whatever the MACHINE had latched — <c>GetKeyState</c> is process-wide and set by
    /// real input from any process.
    /// </para>
    ///
    /// <para>
    /// Internal only, where <see cref="TreeView.PressNode"/> is protected as well: nothing derives from
    /// this control across an assembly boundary, so widening it further would buy nothing.
    /// </para>
    /// </summary>
    internal void ClickRow(bool ctrl, bool shift)
    {
        if (_suppressClick)
        {
            _suppressClick = false;
            return;
        }

        if (_isBusy)
            return; // §6 Busy row: input ignored — skeleton rows are not items

        base.OnClick();

        if (_hoveredIndex < 0 || _hoveredIndex >= _items.Count)
            return;

        long now = Environment.TickCount64;
        bool isDoubleClick = _hoveredIndex == _lastActivateIndex && now - _lastActivateTick <= NativeMethods.GetDoubleClickTime();
        _lastActivateTick = now;
        _lastActivateIndex = _hoveredIndex;

        if (SelectionMode == ListSelectionMode.Multiple)
        {
            SelectFromClick(_hoveredIndex, ctrl, shift);
        }
        else
        {
            SelectedIndex = _hoveredIndex;
        }

        if (isDoubleClick)
        {
            _lastActivateTick = 0;
            _lastActivateIndex = -1;
            ItemActivated?.Invoke(_hoveredIndex);
        }
        else if (ActivateOnClick && SelectionMode == ListSelectionMode.One)
        {
            ItemActivated?.Invoke(_hoveredIndex);
        }
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        Invalidate();
    }

    // ── Keyboard interaction ──

    protected internal override bool OnKeyDown(int keyCode) => OnKeyDown(keyCode, ControlIsDown());

    internal bool OnKeyDown(int keyCode, bool ctrl)
    {
        base.OnKeyDown(keyCode);

        if (_isBusy)
            return false; // §6 Busy row: input ignored — focus stays for when the rows return

        switch (keyCode)
        {
            case 0x41 when ctrl && SelectionMode == ListSelectionMode.Multiple && _items.Count > 0: // Ctrl+A
                SelectAll();
                return true;

            case 0x0D: // VK_RETURN — activate the selected item
                if (_selectedIndex >= 0 && _selectedIndex < _items.Count)
                {
                    ItemActivated?.Invoke(_selectedIndex);
                    return true;
                }
                return false;

            case 0x28: // VK_DOWN — always consumed: at minimum re-confirms scroll visibility
                if (_selectedIndex < _items.Count - 1)
                {
                    if (SelectionMode == ListSelectionMode.One)
                        SelectedIndex = _selectedIndex + 1;
                    else
                        MoveSelectionTo(_selectedIndex + 1);
                }
                EnsureVisible(_selectedIndex);
                return true;

            case 0x26: // VK_UP — always consumed: at minimum re-confirms scroll visibility
                if (_selectedIndex > 0)
                {
                    if (SelectionMode == ListSelectionMode.One)
                        SelectedIndex = _selectedIndex - 1;
                    else
                        MoveSelectionTo(_selectedIndex - 1);
                }
                EnsureVisible(_selectedIndex);
                return true;

            case 0x20: // VK_SPACE
                if (SelectionMode == ListSelectionMode.Multiple && _selectedIndex >= 0)
                {
                    if (!_selectedIndices.Remove(_selectedIndex))
                        _selectedIndices.Add(_selectedIndex);
                    Invalidate();
                    SelectionChanged?.Invoke(_selectedIndex);
                    return true;
                }
                return false;
        }
        return false;
    }

    protected internal override void OnChar(char c)
    {
        base.OnChar(c);

        // Space is the multi-select toggle (OnKeyDown), so it never starts or extends a prefix there.
        if (!TypeAhead || _isBusy || char.IsControl(c) || (c == ' ' && SelectionMode == ListSelectionMode.Multiple))
            return;

        int index = _typeAhead.Append(c, _items.Count, _selectedIndex, i => _items[i], static _ => true);
        if (index < 0)
            return;
        SelectFromClick(index, ctrl: false, shift: false);
        EnsureVisible(index);
    }

    private void SelectAll()
    {
        _selectedIndices.Clear();
        for (int i = 0; i < _items.Count; i++)
            _selectedIndices.Add(i);
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

    private void MoveSelectionTo(int index)
    {
        _selectedIndex = index;
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

    /// <summary>
    /// Resolve a Multiple-mode left-click into a selection change, honoring Ctrl (toggle) and Shift
    /// (inclusive range from the last anchor) — mirrors TreeView.Selection's SelectFromClick. A plain
    /// click always replaces the selection with just <paramref name="index"/> (Explorer's behaviour),
    /// not the toggle-every-click behaviour this shipped with originally.
    /// </summary>
    private void SelectFromClick(int index, bool ctrl, bool shift)
    {
        if (shift && _selectionAnchor >= 0)
        {
            SelectRange(_selectionAnchor, index);
            return;
        }

        if (ctrl)
        {
            if (!_selectedIndices.Remove(index))
                _selectedIndices.Add(index);
        }
        else
        {
            _selectedIndices.Clear();
            _selectedIndices.Add(index);
        }

        _selectionAnchor = index;
        _selectedIndex = index;
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

    /// <summary>Select the inclusive index range between <paramref name="anchor"/> and <paramref name="target"/>.</summary>
    private void SelectRange(int anchor, int target)
    {
        // Items is a public, mutable list with no change notification, so a stale anchor left over
        // from a shrunk item set names nothing to range from — fall back to a plain replace, mirroring
        // TreeView.Selection.SelectRange's SelectOnly fallback when the anchor node is no longer in
        // the flat list.
        if (anchor < 0 || anchor >= _items.Count)
        {
            SelectFromClick(target, ctrl: false, shift: false);
            return;
        }

        int a = Math.Min(anchor, target);
        int b = Math.Min(Math.Max(anchor, target), _items.Count - 1);
        _selectedIndices.Clear();
        for (int i = a; i <= b; i++)
            _selectedIndices.Add(i);

        // The anchor itself does not move with a Shift-click — a further Shift-click still ranges
        // from the same start, matching Explorer and TreeView.Selection's SelectRange.
        _selectedIndex = target;
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

    /// <summary>
    /// Drops every selected index and the Shift-range anchor without touching <see cref="SelectedIndex"/>
    /// or raising <see cref="SelectionChanged"/> — for a consumer (e.g. a listing rebuild, or an
    /// insert/remove that shifts row positions) that already manages its own selection reset and must
    /// not carry stale absolute indices into a different item set.
    /// </summary>
    internal void ClearMultiSelection()
    {
        _selectedIndices.Clear();
        _selectionAnchor = -1;
    }

    internal void SelectFromClickForTest(int index, bool ctrl, bool shift) => SelectFromClick(index, ctrl, shift);

    /// <summary>
    /// The live Ctrl/Shift state, for the paths a real person drives. Every OTHER path takes its
    /// modifiers as arguments: this table is process-wide, so reading it anywhere a test can reach
    /// makes that test depend on what the rest of the desktop is holding down.
    /// </summary>
    private static bool ControlIsDown() => InputState.IsKeyDown(0x11); // VK_CONTROL

    private static bool ShiftIsDown() => InputState.IsKeyDown(0x10); // VK_SHIFT

    private void EnsureVisible(int index)
    {
        if (index < 0)
            return;

        int itemTop = index * ItemStride;
        int itemBottom = itemTop + ItemHeight;

        int cur = _scroller.Offset;
        int target = cur;
        if (itemTop < cur)
            target = itemTop;
        else if (itemBottom > cur + ViewHeight)
            target = itemBottom - ViewHeight;
        ScrollSnapTo(Math.Clamp(target, 0, MaxScroll));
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
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    // ── Layout ──

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        NotifyIfResized(); // visual-node mode: an arrange is the only size signal (no WM_SIZE)
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        NotifyIfResized(); // HWND mode: WM_SIZE, which arrives without an arrange
    }

    public override Size MeasureOverride(Size available)
    {
        int h;
        if (HasExplicitHeight)
        {
            h = AuthoredHeight;
        }
        else
        {
            var visibleItems = Math.Min(_items.Count, 6);
            h = HeightForRows(visibleItems);
        }

        // 200 is the bordered default width; Padding widens it rather than narrowing the rows.
        var w = HasExplicitWidth ? AuthoredWidth : Math.Min(200 + Padding.Horizontal, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    // ── Hosted item controls ──

    /// <summary>
    /// The row's content rectangle in the list's own coordinates (the space of OnMouseDown's x/y),
    /// matching the render inset so hit-testing lands exactly where the content was drawn. The one
    /// source of row geometry: the paint pass, the hosted-control hit-test, <see cref="ItemIndexAt"/>
    /// (its inverse), and any <see cref="RowEditor"/> overlay all read it, so none of them can drift.
    /// Re-deriving it from <see cref="ItemHeight"/> would miss the +2 stride, the content box (border and
    /// <see cref="Control.Padding"/>), the top pad, the fill inset, and the scrollbar reserve.
    /// </summary>
    internal Layout.Rectangle RowContentRect(int index)
    {
        var box = LocalContentBox();
        int reserve = ContentHeight > box.Height ? ScrollbarPainter.StripWidth : 0;
        const int fillInset = 2;
        const int topPad = 2;
        int x = box.X + fillInset;
        int y = box.Y + topPad + index * ItemStride - _scroller.Offset;
        int width = Math.Max(0, box.Width - fillInset * 2 - reserve);
        return new Layout.Rectangle(x, y, width, ItemHeight);
    }

    /// <summary>
    /// Where a hosted <see cref="ItemControl"/> or <see cref="ItemTemplate"/> row is drawn: <see cref="RowContentRect"/>
    /// inset by the density-tracked <see cref="ThemeTokens.SpacingSm"/> (horizontal) and <see cref="ThemeTokens.SpacingXs"/>
    /// (vertical) — the plain-text row already pads itself, but the hosted paths previously passed the raw 2px
    /// fill inset straight through, leaving custom content flush against the row edge. Both hosted render sites
    /// AND the hosted hit path (<see cref="TryItemControlMouseDown"/>, plus the press-drag/press-release
    /// forwarding in <see cref="OnMouseMove"/>/<see cref="OnMouseUp"/> for an already-pressed hosted control)
    /// read this — not <see cref="RowContentRect"/> directly — so render, press, drag, and release all share
    /// the SAME origin (<see cref="TryItemControlMouseDown"/> only guards the X bound, so a press within the
    /// top/bottom margin still reaches the hosted control via <see cref="HostedControlSlot"/>'s existing
    /// forgiving fallback, with a negative local Y — that is pre-existing slot behavior, not something this
    /// rect changes). <see cref="RowContentRect"/> itself stays the FULL row for <see cref="RowEditor"/> and
    /// <see cref="ItemIndexAt"/>.
    /// </summary>
    internal Layout.Rectangle HostedContentRect(int index)
    {
        var row = RowContentRect(index);
        int insetX = Tokens.SpacingSm;
        int insetY = Tokens.SpacingXs;
        return new Layout.Rectangle(
            row.X + insetX,
            row.Y + insetY,
            Math.Max(0, row.Width - insetX * 2),
            Math.Max(0, row.Height - insetY * 2)
        );
    }

    /// <summary>The row index under a control-local y, or -1 when outside the item set.</summary>
    private int ItemIndexAt(int y)
    {
        var box = LocalContentBox();
        if (y < box.Y || y >= box.Y + box.Height)
            return -1;
        int index = (y - box.Y - 2 + _scroller.Offset) / ItemStride;
        return index >= 0 && index < _items.Count ? index : -1;
    }

    /// <summary>Mirrors TreeView/DataGrid's guard of the same name: a click on the vertical scrollbar
    /// strip must never be mistaken for a click on whatever row its y happens to fall within.</summary>
    private bool InScrollbarStrip(int x) =>
        ContentHeight > ViewHeight && x >= _scrollbarTrack.X && x < _scrollbarTrack.X + _scrollbarTrack.Width;

    /// <summary>
    /// Lazily builds (and attaches) the control hosting row <paramref name="index"/>, caching one
    /// instance per index. Re-attempts owner-window wiring on every call (cheap, idempotent) so a
    /// control built before the list is shown still attaches once the window exists.
    /// </summary>
    private Control GetOrCreateItemControl(int index)
    {
        if (!_itemControls.TryGetValue(index, out var control))
        {
            control = ItemControl!(index);
            // The list paints no fill of its own, so hosted rows rest on whatever the list rests on.
            control.HostSurfaceOverride ??= HostSurface;
            _itemSlot.CaptureIntent(control);
            _itemControls[index] = control;
        }

        control.IsVisualNode = true;
        if (control.OwnerWindow is null)
        {
            control.OwnerWindow = OwnerWindow ?? FindOwnerWindow();
            if (control is ContainerControl cc)
                ContainerControl.PropagateVisualMode(cc);
        }
        return control;
    }

    /// <summary>
    /// Re-asserts keyboard focus on the open row editor's field from inside a mouse-down dispatch. The
    /// hosted editor lives outside the list's child tree, so <c>InputRouter</c>'s hit resolves to the
    /// list and its post-dispatch click focus would land there — blurring the field and committing the
    /// very session the press belongs to. Focusing the field during the dispatch makes the router record
    /// a redirect and leave the focus alone. <c>focusVisible: false</c> keeps the mouse modality
    /// ringless even when the session was opened from the keyboard.
    /// </summary>
    private void RefocusRowEditorField()
    {
        // Only a TextBox editor is focus-managed here, mirroring InlineEditorHost.Open: a composite
        // editor decides which of its inner controls holds focus, which is consumer knowledge.
        if (RowEditor?.Editor is TextBox field)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.SetFocus(field, focusVisible: false);
    }

    private bool TryItemControlMouseDown(int x, int y)
    {
        int index = ItemIndexAt(y);
        if (index < 0)
            return false;
        var content = HostedContentRect(index);
        if (x < content.X || x >= content.X + content.Width)
            return false;

        var host = GetOrCreateItemControl(index);
        var (target, lx, ly) = _itemSlot.HitTest(host, content, x, y);
        // An interactive control (focusable like a Button/Slider, or mouse-driven like a RatingGroup
        // that shows a Hand cursor) owns the click; a display-only control falls through to selection.
        if (!target.Focusable && target.Cursor != CursorType.Hand)
            return false;

        _pressedItemControl = target;
        _pressedItemHost = host;
        _pressedItemIndex = index;
        target.IsPressed = true;
        target.OnMouseDown(MouseButton.Left, lx, ly);
        // Capture to the LIST (overriding any self-capture the control just took, e.g. Slider) so
        // drag moves route back here and are re-forwarded with correct row-local coords.
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        Invalidate();
        return true;
    }

    /// <summary>Dispose the hosted controls outside the visible window (or past the item count).</summary>
    private void PruneItemControls(int firstVisible, int lastVisible)
    {
        List<int>? dead = null;
        foreach (var index in _itemControls.Keys)
            if (index < firstVisible || index > lastVisible || index >= _items.Count)
                (dead ??= []).Add(index);

        if (dead is null)
            return;
        foreach (var index in dead)
            DisposeItemControl(index);
    }

    private void DisposeItemControl(int index)
    {
        if (!_itemControls.Remove(index, out var control))
            return;
        if (ReferenceEquals(_pressedItemHost, control) || ReferenceEquals(_pressedItemControl, control))
        {
            _pressedItemControl = null;
            _pressedItemHost = null;
            _pressedItemIndex = -1;
        }
        _itemSlot.Forget(control);
        control.OwnerWindow = null;
        control.Dispose();
    }

    private void ClearItemControls()
    {
        foreach (var control in _itemControls.Values)
        {
            _itemSlot.Forget(control);
            control.OwnerWindow = null;
            control.Dispose();
        }
        _itemControls.Clear();
        _pressedItemControl = null;
        _pressedItemHost = null;
        _pressedItemIndex = -1;
    }

    protected override void OnDisposing()
    {
        base.OnDisposing();
        ClearItemControls();
        DisposeRowTooltip();
    }
}
