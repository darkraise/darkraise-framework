namespace Darkraise.Win32UI.Controls;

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
    /// Register a clickable action region within this item.
    /// When clicked, <see cref="ListBox.ItemAction"/> fires with the actionId.
    /// </summary>
    public void AddAction(string actionId, float x, float y, float w, float h) =>
        Owner.RegisterAction(Index, actionId, x, y, w, h);

    /// <summary>Draw an icon at the given position using theme stroke style.</summary>
    public void DrawIcon(IDrawingContext ctx, IconKind kind, float x, float y, float size, float strokeWidth = 2f)
    {
        var color = IsSelected ? Tokens.Primary.Foreground : Tokens.Foreground;
        DrawIcon(ctx, kind, x, y, size, color, strokeWidth);
    }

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

public class ListBox : Control, IScrollable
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
    private int _scrollY;
    private int _itemHeight;
    private bool _suppressClick;

    public List<string> Items => _items;
    public HashSet<int> SelectedIndices => _selectedIndices;

    public ListSelectionMode SelectionMode { get; set; } = ListSelectionMode.Single;
    public bool ShowBorder { get; set; } = true;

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

    public event Action<int>? SelectionChanged;

    protected override string GetWindowClassName() => "DarkraiseListBox";

    // ── Scroll metrics ──

    private int ItemStride => ItemHeight + 2;
    private int ContentHeight => _items.Count * ItemStride - (_items.Count > 0 ? 2 : 0) + 4;
    private int ViewHeight => Height - (ShowBorder ? 2 : 0);
    private int MaxScroll => Math.Max(0, ContentHeight - ViewHeight);

    // ── IScrollable ──

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (horizontal || MaxScroll <= 0)
            return false;

        int scrollAmount = delta / NativeConstants.WHEEL_DELTA * 3 * 20;
        int previous = _scrollY;
        _scrollY = Math.Clamp(_scrollY - scrollAmount, 0, MaxScroll);
        if (_scrollY == previous)
            return false;
        Invalidate();
        return true;
    }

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
            FocusRing = IsFocusVisible && ShowBorder ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var itemHeight = ItemHeight;
        var padding = Tokens.SpacingSm + 2;
        var itemStride = ItemStride;

        var state = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, w, h);
        _actionAreas.Clear();

        float topPad = 2f;
        float fillInset = 2f;
        float fillRadius = Tokens.RadiusSm;
        int firstVisible = (int)(_scrollY / itemStride);
        int lastVisible = (int)((_scrollY + h) / itemStride);

        for (int i = firstVisible; i <= lastVisible && i < _items.Count; i++)
        {
            var itemY = contentArea.Y + topPad + i * itemStride - _scrollY;
            var isSelected = _selectedIndices.Contains(i);
            var isHovered = i == _hoveredIndex && !isSelected;

            if (isSelected)
                ctx.FillRoundedRect(
                    contentArea.X + fillInset,
                    itemY,
                    w - fillInset * 2,
                    itemHeight,
                    fillRadius,
                    Tokens.Primary.Base
                );
            else if (isHovered)
                ctx.FillRoundedRect(contentArea.X + fillInset, itemY, w - fillInset * 2, itemHeight, fillRadius, Tokens.Surface2);

            if (ItemTemplate is not null)
            {
                var itemContext = new ListBoxItemContext
                {
                    Index = i,
                    Text = _items[i],
                    Bounds = new Layout.Rectangle(
                        (int)(contentArea.X + fillInset),
                        (int)itemY,
                        (int)(w - fillInset * 2),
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
                var textColor = isSelected ? Tokens.Primary.Foreground : Tokens.Foreground;
                Renderer.DrawText(
                    ctx,
                    _items[i],
                    textColor,
                    contentArea.X + padding,
                    itemY,
                    w - padding * 2,
                    itemHeight,
                    Tokens.FontSizeMd,
                    Tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1
                );
            }
        }

        // Scrollbar thumb
        if (ContentHeight > h)
        {
            float trackH = h - 4;
            float thumbH = Math.Max(20, trackH * h / ContentHeight);
            float thumbY = contentArea.Y + 2 + (trackH - thumbH) * _scrollY / MaxScroll;
            float thumbX = contentArea.X + w - 8;
            ctx.FillRoundedRect(thumbX, thumbY, 6, thumbH, 3, Tokens.ForegroundSubtle);
        }

        ctx.RestoreState(state);
    }

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        var index = (y - 2 + _scrollY) / ItemStride;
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

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;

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

        base.OnClick();

        if (_hoveredIndex < 0 || _hoveredIndex >= _items.Count)
            return;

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

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        Invalidate();
    }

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
        if (index < 0)
            return;

        int itemTop = index * ItemStride;
        int itemBottom = itemTop + ItemHeight;

        if (itemTop < _scrollY)
            _scrollY = itemTop;
        else if (itemBottom > _scrollY + ViewHeight)
            _scrollY = itemBottom - ViewHeight;

        _scrollY = Math.Clamp(_scrollY, 0, MaxScroll);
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
