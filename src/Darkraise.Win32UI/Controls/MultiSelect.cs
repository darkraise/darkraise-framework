namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class MultiSelect : Control, IFrameTickable
{
    public MultiSelect()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<string> _items = [];
    private readonly HashSet<int> _selectedIndices = [];
    private readonly List<(float X, float Y, float W, float H, int Index)> _removeHitAreas = [];
    private Popover? _popover;
    private MultiSelectList? _list;
    private bool _suppressClick;

    // Dropdown chevron rotation: 0° points down (closed), 180° points up (open).
    private readonly AngleTween _chevron = new();

    public List<string> Items => _items;
    public IReadOnlySet<int> SelectedIndices => _selectedIndices;

    public IReadOnlyList<string> SelectedItems =>
        _selectedIndices.Order().Where(i => i < _items.Count).Select(i => _items[i]).ToList();

    public string Placeholder { get; set; } = "Select…";
    public bool IsOpen => _popover?.IsOpen ?? false;

    public event Action<IReadOnlySet<int>>? SelectionChanged;

    protected override string GetWindowClassName() => "DarkraiseMultiSelect";

    public void Select(int index)
    {
        if (index < 0 || index >= _items.Count)
            return;
        if (!_selectedIndices.Add(index))
            return;
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndices);
    }

    public void Deselect(int index)
    {
        if (!_selectedIndices.Remove(index))
            return;
        Invalidate();
        _list?.Invalidate();
        SelectionChanged?.Invoke(_selectedIndices);
    }

    public void Toggle(int index)
    {
        if (index < 0 || index >= _items.Count)
            return;
        if (!_selectedIndices.Remove(index))
            _selectedIndices.Add(index);
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndices);
    }

    public void SelectAll()
    {
        for (int i = 0; i < _items.Count; i++)
            _selectedIndices.Add(i);
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndices);
    }

    public void ClearSelection()
    {
        if (_selectedIndices.Count == 0)
            return;
        _selectedIndices.Clear();
        Invalidate();
        SelectionChanged?.Invoke(_selectedIndices);
    }

    // ── Click / Popover ──

    protected internal override void OnClick()
    {
        if (_suppressClick)
        {
            _suppressClick = false;
            return;
        }
        EnsurePopover();
        base.OnClick();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;

        foreach (var (rx, ry, rw, rh, index) in _removeHitAreas)
        {
            if (x >= rx && x < rx + rw && y >= ry && y < ry + rh)
            {
                _suppressClick = true;
                Deselect(index);
                return;
            }
        }
    }

    // ── Box style ──

    protected override BoxStyle ComputeBoxStyle()
    {
        var borderColor =
            IsOpen ? Tokens.BorderFocus
            : IsFocused ? Tokens.BorderFocus
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.Surface1,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    // ── Paint ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var padding = Tokens.SpacingSm;

        // Dropdown chevron — rotates from down (closed) to up (open).
        float iconSize = 16f;
        float iconX = contentArea.X + w - padding - 2 - iconSize;
        float iconY = contentArea.Y + (h - iconSize) / 2f;
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronDown,
            iconX,
            iconY,
            iconSize,
            Tokens.ForegroundMuted,
            rotationDeg: _chevron.Current
        );

        float areaLeft = contentArea.X + padding;
        float areaRight = iconX - padding;

        _removeHitAreas.Clear();

        if (_selectedIndices.Count == 0)
        {
            if (!string.IsNullOrEmpty(Placeholder))
            {
                Renderer.DrawText(
                    ctx,
                    Placeholder,
                    Tokens.ForegroundSubtle,
                    areaLeft + 2,
                    contentArea.Y,
                    areaRight - areaLeft - 2,
                    h,
                    Tokens.FontSizeMd,
                    Tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1
                );
            }
            return;
        }

        // Draw tags
        float tagH = 22f;
        float tagRadius = Tokens.RadiusSm;
        float tagPadLeft = 6f;
        float tagPadRight = 2f;
        float tagGap = 4f;
        float tagFontSize = Tokens.FontSizeSm;
        float removeW = 16f;
        float curX = areaLeft;
        float tagY = contentArea.Y + (h - tagH) / 2f;

        var sorted = _selectedIndices.Order().ToList();
        int drawn = 0;

        foreach (int idx in sorted)
        {
            if (idx >= _items.Count)
                continue;
            var text = _items[idx];
            var textSize = Renderer.MeasureText(text, tagFontSize);
            float tagW = tagPadLeft + textSize.Width + tagPadRight + removeW + tagPadRight;

            // Check if this tag fits; if not, draw overflow badge
            float remaining = sorted.Count - drawn;
            if (remaining > 1)
            {
                var overflowText = $"+{(int)remaining - 1}";
                float overflowW = tagPadLeft + Renderer.MeasureText(overflowText, tagFontSize).Width + tagPadLeft;
                if (curX + tagW + tagGap + overflowW > areaRight)
                {
                    // Draw overflow badge
                    ctx.FillRoundedRect(curX, tagY, overflowW, tagH, tagRadius, Tokens.Surface3);
                    Renderer.DrawText(
                        ctx,
                        overflowText,
                        Tokens.ForegroundMuted,
                        curX,
                        tagY,
                        overflowW,
                        tagH,
                        tagFontSize,
                        Tokens.FontWeightMedium,
                        hAlign: 1,
                        vAlign: 1
                    );
                    break;
                }
            }
            else if (curX + tagW > areaRight)
            {
                var overflowText = $"+{(int)remaining}";
                float overflowW = tagPadLeft + Renderer.MeasureText(overflowText, tagFontSize).Width + tagPadLeft;
                ctx.FillRoundedRect(curX, tagY, overflowW, tagH, tagRadius, Tokens.Surface3);
                Renderer.DrawText(
                    ctx,
                    overflowText,
                    Tokens.ForegroundMuted,
                    curX,
                    tagY,
                    overflowW,
                    tagH,
                    tagFontSize,
                    Tokens.FontWeightMedium,
                    hAlign: 1,
                    vAlign: 1
                );
                break;
            }

            // Tag background
            ctx.FillRoundedRect(curX, tagY, tagW, tagH, tagRadius, Tokens.Surface3);

            // Tag text
            Renderer.DrawText(
                ctx,
                text,
                Tokens.Foreground,
                curX + tagPadLeft,
                tagY,
                textSize.Width + 2,
                tagH,
                tagFontSize,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );

            // "×" remove button
            float removeX = curX + tagW - removeW - tagPadRight;
            float removeY = tagY;

            // Draw "×"
            float xSize = 3.5f;
            float xCenterX = removeX + removeW / 2f;
            float xCenterY = removeY + tagH / 2f;
            ctx.DrawLine(xCenterX - xSize, xCenterY - xSize, xCenterX + xSize, xCenterY + xSize, Tokens.ForegroundMuted, 1.5f);
            ctx.DrawLine(xCenterX + xSize, xCenterY - xSize, xCenterX - xSize, xCenterY + xSize, Tokens.ForegroundMuted, 1.5f);

            _removeHitAreas.Add((removeX, removeY, removeW, tagH, idx));

            curX += tagW + tagGap;
            drawn++;
        }
    }

    // ── Input ──

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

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

    protected internal override void OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        switch (keyCode)
        {
            case 0x28: // VK_DOWN
                if (IsOpen)
                    _list?.MoveHighlight(1);
                break;
            case 0x26: // VK_UP
                if (IsOpen)
                    _list?.MoveHighlight(-1);
                break;
            case 0x0D: // VK_RETURN
            case 0x20: // VK_SPACE
                if (IsOpen)
                    _list?.ToggleHighlighted();
                else
                {
                    EnsurePopover();
                    _popover!.IsOpen = true;
                }
                break;
            case 0x1B: // VK_ESCAPE
                if (IsOpen)
                    _popover!.IsOpen = false;
                break;
        }
    }

    // ── Measure ──

    public override Size MeasureOverride(Size available)
    {
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var w = Width > 0 ? Width : Math.Min(200, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _list?.Invalidate();
    }

    // ── Popover lifecycle ──

    private void EnsurePopover()
    {
        if (_popover is not null)
            return;

        _list = new MultiSelectList(this);

        _popover = new Popover
        {
            Target = this,
            Content = _list,
            Placement = PopoverPlacement.BottomStart,
            ContentPadding = 0,
            DismissOnTriggerClick = false,
        };
        _popover.Opened += () =>
        {
            RotateChevron(180f);
            InvalidateBoxStyle();
            Invalidate();
        };
        _popover.Closed += () =>
        {
            RotateChevron(0f);
            InvalidateBoxStyle();
            Invalidate();
        };
    }

    private void RotateChevron(float targetDeg)
    {
        _chevron.To(targetDeg);
        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!_chevron.Tick(deltaMs))
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    // ── Dropdown list content ──

    internal class MultiSelectList : Control
    {
        private readonly MultiSelect _owner;
        private int _highlightedIndex;

        public MultiSelectList(MultiSelect owner)
        {
            _owner = owner;
            Cursor = CursorType.Hand;
        }

        public void MoveHighlight(int delta)
        {
            var count = _owner._items.Count;
            if (count == 0)
                return;
            _highlightedIndex = Math.Clamp(_highlightedIndex + delta, 0, count - 1);
            Invalidate();
        }

        public void ToggleHighlighted()
        {
            if (_highlightedIndex >= 0 && _highlightedIndex < _owner._items.Count)
            {
                _owner.Toggle(_highlightedIndex);
                Invalidate();
            }
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
        {
            var tokens = _owner.Tokens;
            var w = contentArea.Width;
            var itemHeight = tokens.ControlHeight;
            var padding = tokens.SpacingSm + 2;
            var items = _owner._items;
            float checkSize = tokens.SpacingLg + 2;
            float checkRadius = tokens.RadiusSm;

            for (int i = 0; i < items.Count && i < 8; i++)
            {
                var itemY = contentArea.Y + i * itemHeight;
                bool isSelected = _owner._selectedIndices.Contains(i);
                bool isHighlighted = i == _highlightedIndex;

                if (isHighlighted)
                    ctx.FillRectangle(contentArea.X, itemY, w, itemHeight, tokens.Surface2);

                // Check indicator
                float checkX = contentArea.X + padding;
                float checkY = itemY + (itemHeight - checkSize) / 2f;

                if (isSelected)
                {
                    ctx.FillRoundedRect(checkX, checkY, checkSize, checkSize, checkRadius, tokens.Primary.Base);
                    var white = Color.FromArgb(255, 255, 255, 255);
                    float scale = checkSize / 18f;
                    ctx.DrawLine(checkX + 4 * scale, checkY + 9 * scale, checkX + 7 * scale, checkY + 12 * scale, white, 2f);
                    ctx.DrawLine(checkX + 7 * scale, checkY + 12 * scale, checkX + 13 * scale, checkY + 6 * scale, white, 2f);
                }
                else
                {
                    ctx.FillRoundedRect(checkX, checkY, checkSize, checkSize, checkRadius, tokens.Surface1);
                    ctx.DrawRoundedRect(checkX, checkY, checkSize, checkSize, checkRadius, tokens.Border);
                }

                // Text
                float textX = checkX + checkSize + tokens.SpacingSm;
                ThemeRenderer.Instance.DrawText(
                    ctx,
                    items[i],
                    tokens.Foreground,
                    textX,
                    itemY,
                    w - textX + contentArea.X,
                    itemHeight,
                    tokens.FontSizeMd,
                    tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1
                );
            }
        }

        protected internal override void OnMouseMove(int x, int y)
        {
            base.OnMouseMove(x, y);

            var itemHeight = _owner.Tokens.ControlHeight;
            if (itemHeight <= 0)
                return;
            var index = Math.Clamp(y / itemHeight, 0, _owner._items.Count - 1);

            if (index != _highlightedIndex)
            {
                _highlightedIndex = index;
                Invalidate();
            }
        }

        protected internal override void OnClick()
        {
            base.OnClick();
            ToggleHighlighted();
        }

        public override Size MeasureOverride(Size available)
        {
            var itemHeight = _owner.Tokens.ControlHeight;
            var maxVisible = Math.Min(_owner._items.Count, 8);
            // _owner.Width is 0 until arranged; the dropdown is measured during Popover.Open
            // (before arrange), so fall back to the offered width to avoid collapsing to 0.
            return new Size(_owner.Width > 0 ? _owner.Width : available.Width, maxVisible * itemHeight);
        }
    }
}
