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
    internal ListBox Owner { get; init; }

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
        Owner.RegisterAction(Index, actionId, x, y, w, h);

    /// <summary>Draw an icon at the given position using theme stroke style.</summary>
    public void DrawIcon(IDrawingContext ctx, IconKind kind, float x, float y, float size, float strokeWidth = 2f) =>
        DrawIcon(ctx, kind, x, y, size, Foreground, strokeWidth);

    /// <summary>Draw an icon at the given position with explicit color.</summary>
    public void DrawIcon(IDrawingContext ctx, IconKind kind, float x, float y, float size, Color color, float strokeWidth = 2f)
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;

        var scale = size / 24f;
        var state = ctx.SaveState();
        ctx.Translate(x, y);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(path, color, strokeWidth, lineCap: NativeConstants.LineCapRound, lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }
}

public class ListBox : Control, IScrollable, IFrameTickable
{
    public ListBox()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<string> _items = [];
    private readonly HashSet<int> _selectedIndices = [];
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

    public List<string> Items => _items;
    public HashSet<int> SelectedIndices => _selectedIndices;

    internal int ScrollOffsetForTest => _scroller.Offset;
    internal bool IsScrollAnimatingForTest => _scroller.IsAnimating;
    internal int HoveredIndexForTest => _hoveredIndex;

    internal void ItemActivatedForTest(int index) => ItemActivated?.Invoke(index);

    public ListSelectionMode SelectionMode { get; set; } = ListSelectionMode.Single;
    public bool ShowBorder { get; set; } = true;

    /// <summary>
    /// When true, a single click on an item raises <see cref="ItemActivated"/> (in addition to
    /// the usual double-click / Enter). Suits dropdown-style lists where one click should commit
    /// and dismiss. Single-selection only. Defaults to false.
    /// </summary>
    public bool ActivateOnClick { get; set; }

    /// <summary>Custom item height. 0 = use theme default (ControlHeight).</summary>
    public int ItemHeight
    {
        get => _itemHeight > 0 ? _itemHeight : Tokens.ControlHeight;
        set => _itemHeight = value;
    }

    /// <summary>
    /// Custom item renderer. When set, replaces the default text rendering.
    /// The ListBox still draws the selection/hover background.
    /// </summary>
    public Action<IDrawingContext, ListBoxItemContext>? ItemTemplate { get; set; }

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
            if (_selectedIndex == clamped)
                return;
            _selectedIndex = clamped;

            if (SelectionMode == ListSelectionMode.Single)
            {
                _selectedIndices.Clear();
                if (clamped >= 0)
                    _selectedIndices.Add(clamped);
            }

            Invalidate();
            SelectionChanged?.Invoke(_selectedIndex);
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
            _scroller.SnapTo(0);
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
    private int ContentHeight => _items.Count * ItemStride - (_items.Count > 0 ? 2 : 0) + 4;
    private int ViewHeight => Height - (ShowBorder ? 2 : 0);
    private int MaxScroll => Math.Max(0, ContentHeight - ViewHeight);

    // ── IScrollable ──

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (_isBusy || horizontal || MaxScroll <= 0 || _scrollbar.IsDragging)
            return false;

        int scrollAmount = delta / NativeConstants.WHEEL_DELTA * 3 * 20;
        if (!_scroller.ScrollByPixels(scrollAmount, MaxScroll))
            return false;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        Invalidate();
        _pendingHoverRefresh = true;
        return true;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool animating = _scroller.Tick(deltaMs, MaxScroll);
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
            FocusRing =
                IsFocusVisible && ShowBorder
                    ? _hasError
                        ? FocusRing.ForColorSet(Tokens, Tokens.Destructive)
                        : FocusRing.Default(Tokens)
                    : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        _scroller.ClampTo(MaxScroll);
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
            return;
        }

        bool overflowing = ContentHeight > h;
        int reserve = overflowing ? ScrollbarPainter.StripWidth : 0;
        int firstVisible = (int)(_scroller.Offset / itemStride);
        int lastVisible = (int)((_scroller.Offset + h) / itemStride);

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

            if (ItemTemplate is not null)
            {
                var itemContext = new ListBoxItemContext
                {
                    Index = i,
                    Text = _items[i],
                    Bounds = new Layout.Rectangle(
                        (int)(contentArea.X + fillInset),
                        (int)itemY,
                        (int)(w - fillInset * 2 - reserve),
                        itemHeight
                    ),
                    IsSelected = isSelected,
                    IsHovered = isHovered,
                    Tokens = Tokens,
                    Owner = this,
                };
                ItemTemplate(ctx, itemContext);
            }
            else
            {
                Renderer.DrawText(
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
                    vAlign: 1
                );
            }
        }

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
    }

    internal void PaintContentForTest(IDrawingContext ctx, Layout.Rectangle contentArea) => OnPaintContent(ctx, contentArea);

    // ── Mouse interaction ──

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        _suppressClick = false;
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;

        if (_scrollbar.BeginDrag(_scrollbarTrack, x, y, _scroller.Offset, ContentHeight, ViewHeight) is int offset)
        {
            _scroller.SnapTo(Math.Clamp(offset, 0, MaxScroll));
            _suppressClick = true;
            if (_scrollbar.IsDragging) // stepper clicks don't drag — capturing would leak
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            Invalidate();
        }
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        if (_scrollbar.IsDragging)
        {
            _scroller.SnapTo(Math.Clamp(_scrollbar.DragTo(_scrollbarTrack, x, y, ContentHeight, ViewHeight), 0, MaxScroll));
            Invalidate();
            return;
        }

        bool hoverChanged = MaxScroll > 0 ? _scrollbar.UpdateHover(_scrollbarTrack, x, y) : _scrollbar.ClearHover();
        if (hoverChanged)
            Invalidate();

        int newHovered = -1;
        if (!_scrollbar.IsHovered)
        {
            var index = (y - 2 + _scroller.Offset) / ItemStride;
            newHovered = index >= 0 && index < _items.Count ? index : -1;
        }

        if (newHovered != _hoveredIndex)
        {
            _hoveredIndex = newHovered;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_scrollbar.ClearHover())
            Invalidate();
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;

        if (_scrollbar.IsDragging)
        {
            _scrollbar.EndDrag();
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

    protected internal override void OnClick()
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

        if (isDoubleClick)
        {
            _lastActivateTick = 0;
            _lastActivateIndex = -1;
            ItemActivated?.Invoke(_hoveredIndex);
        }
        else if (ActivateOnClick && SelectionMode == ListSelectionMode.Single)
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

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        if (_isBusy)
            return false; // §6 Busy row: input ignored — focus stays for when the rows return

        switch (keyCode)
        {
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
                    if (SelectionMode == ListSelectionMode.Single)
                        SelectedIndex = _selectedIndex + 1;
                    else
                        MoveSelectionTo(_selectedIndex + 1);
                }
                EnsureVisible(_selectedIndex);
                return true;

            case 0x26: // VK_UP — always consumed: at minimum re-confirms scroll visibility
                if (_selectedIndex > 0)
                {
                    if (SelectionMode == ListSelectionMode.Single)
                        SelectedIndex = _selectedIndex - 1;
                    else
                        MoveSelectionTo(_selectedIndex - 1);
                }
                EnsureVisible(_selectedIndex);
                return true;

            case 0x20: // VK_SPACE
                if (SelectionMode == ListSelectionMode.Multiple && _selectedIndex >= 0)
                {
                    if (_selectedIndices.Contains(_selectedIndex))
                        _selectedIndices.Remove(_selectedIndex);
                    else
                        _selectedIndices.Add(_selectedIndex);
                    Invalidate();
                    SelectionChanged?.Invoke(_selectedIndex);
                    return true;
                }
                return false;
        }
        return false;
    }

    private void MoveSelectionTo(int index)
    {
        _selectedIndex = index;
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndex);
    }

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
        _scroller.SnapTo(Math.Clamp(target, 0, MaxScroll));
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

    public override Size MeasureOverride(Size available)
    {
        int itemStride = ItemStride;
        int vertPad = 4;
        int border = ShowBorder ? 2 : 0;

        int h;
        if (HasExplicitHeight)
        {
            h = Height;
        }
        else
        {
            var visibleItems = Math.Min(_items.Count, 6);
            h = visibleItems * itemStride - (visibleItems > 0 ? 2 : 0) + vertPad + border;
        }

        var w = HasExplicitWidth ? Width : Math.Min(200, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }
}
