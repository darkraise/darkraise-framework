namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Scrolling;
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
    private readonly List<(float X, float Y, float W, float H, int Index)> _tagHitAreas = [];
    private int _hoveredTagIndex = -1;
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
        _tagHitAreas.Clear();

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
                        Tokens.FontWeightBold,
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
                    Tokens.FontWeightBold,
                    hAlign: 1,
                    vAlign: 1
                );
                break;
            }

            // Tag background — lift to a hover tone when the cursor is over this tag,
            // so the hovered item responds rather than only the whole control's border.
            bool tagHovered = idx == _hoveredTagIndex;
            var tagBg = tagHovered ? Color.Lerp(Tokens.Surface3, Tokens.Foreground, 0.10f) : Tokens.Surface3;
            ctx.FillRoundedRect(curX, tagY, tagW, tagH, tagRadius, tagBg);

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

            // Draw "×" — brightens from muted to foreground on hover (web parity).
            var removeColor = tagHovered ? Tokens.Foreground : Tokens.ForegroundMuted;
            float xSize = 3.5f;
            float xCenterX = removeX + removeW / 2f;
            float xCenterY = removeY + tagH / 2f;
            ctx.DrawLine(xCenterX - xSize, xCenterY - xSize, xCenterX + xSize, xCenterY + xSize, removeColor, 1.5f);
            ctx.DrawLine(xCenterX + xSize, xCenterY - xSize, xCenterX - xSize, xCenterY + xSize, removeColor, 1.5f);

            _removeHitAreas.Add((removeX, removeY, removeW, tagH, idx));
            _tagHitAreas.Add((curX, tagY, tagW, tagH, idx));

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
        SetHoveredTag(-1);
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        int hovered = -1;
        foreach (var (rx, ry, rw, rh, index) in _tagHitAreas)
        {
            if (x >= rx && x < rx + rw && y >= ry && y < ry + rh)
            {
                hovered = index;
                break;
            }
        }
        SetHoveredTag(hovered);
    }

    private void SetHoveredTag(int index)
    {
        if (index == _hoveredTagIndex)
            return;
        _hoveredTagIndex = index;
        Invalidate();
    }

    internal void PaintContentForTest(IDrawingContext ctx, Layout.Rectangle contentArea) => OnPaintContent(ctx, contentArea);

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

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        switch (keyCode)
        {
            case 0x28: // VK_DOWN — no-op while closed
                if (IsOpen)
                {
                    _list?.MoveHighlight(1);
                    return true;
                }
                return false;
            case 0x26: // VK_UP — no-op while closed
                if (IsOpen)
                {
                    _list?.MoveHighlight(-1);
                    return true;
                }
                return false;
            case 0x0D: // VK_RETURN — always toggles or opens
            case 0x20: // VK_SPACE
                if (IsOpen)
                    _list?.ToggleHighlighted();
                else
                {
                    EnsurePopover();
                    _popover!.IsOpen = true;
                }
                return true;
            case 0x1B: // VK_ESCAPE — only closing the dropdown counts as consumed
                if (IsOpen)
                {
                    _popover!.IsOpen = false;
                    return true;
                }
                return false;
        }
        return false;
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

    internal MultiSelectList CreateDropdownListForTest() => new(this);

    // ── Dropdown list content ──

    internal class MultiSelectList : Control, IScrollable, IFrameTickable
    {
        private const int MaxVisibleRows = 8;
        private readonly MultiSelect _owner;
        private int _highlightedIndex;
        private readonly SmoothScroller _scroller = new();
        private bool _scrolledToSelection;
        private bool _suppressClick;
        private readonly ScrollbarPainter _scrollbar = new();
        private Layout.Rectangle _scrollbarTrack;

        internal int ScrollOffsetForTest => _scroller.Offset;
        internal bool IsScrollAnimatingForTest => _scroller.IsAnimating;

        public MultiSelectList(MultiSelect owner)
        {
            _owner = owner;
            Cursor = CursorType.Hand;
        }

        private int ItemHeight => Math.Max(1, _owner.Tokens.ControlHeight);
        private int VisibleHeight => Math.Min(_owner._items.Count, MaxVisibleRows) * ItemHeight;
        private int MaxScroll => Math.Max(0, _owner._items.Count * ItemHeight - VisibleHeight);

        public void MoveHighlight(int delta)
        {
            var count = _owner._items.Count;
            if (count == 0)
                return;
            _highlightedIndex = Math.Clamp(_highlightedIndex + delta, 0, count - 1);
            EnsureVisible(_highlightedIndex);
            Invalidate();
        }

        /// <summary>Scroll so the row at <paramref name="index"/> is fully within the visible window.</summary>
        private void EnsureVisible(int index)
        {
            int ih = ItemHeight;
            int top = index * ih;
            int bottom = top + ih;
            int offset = _scroller.Offset;
            if (top < offset)
                offset = top;
            else if (bottom > offset + VisibleHeight)
                offset = bottom - VisibleHeight;
            _scroller.SnapTo(Math.Clamp(offset, 0, MaxScroll));
        }

        // Mouse-wheel scrolling for lists taller than MaxVisibleRows (routed by the Popover).
        bool IScrollable.HandleScroll(int delta, bool horizontal)
        {
            if (horizontal || MaxScroll <= 0 || _scrollbar.IsDragging)
                return false;
            int scrollAmount = delta / 120 * ItemHeight * 3;
            if (!_scroller.ScrollByPixels(scrollAmount, MaxScroll))
                return false;
            (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
            Invalidate();
            return true;
        }

        void IFrameTickable.OnFrameTick(float deltaMs)
        {
            bool animating = _scroller.Tick(deltaMs, MaxScroll);
            Invalidate();
            if (!animating)
                OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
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
            var itemHeight = ItemHeight;
            var padding = tokens.SpacingSm + 2;
            var items = _owner._items;
            float checkSize = tokens.SpacingLg + 2;
            float checkRadius = tokens.RadiusSm;

            // On first paint, scroll so the first checked item is in view.
            if (!_scrolledToSelection)
            {
                if (_owner._selectedIndices.Count > 0)
                    EnsureVisible(_owner._selectedIndices.Min());
                _scrolledToSelection = true;
            }

            int reserve = MaxScroll > 0 ? ScrollbarPainter.StripWidth : 0;

            // Render only the visible window (the list scrolls when it exceeds MaxVisibleRows).
            int first = Math.Max(0, _scroller.Offset / itemHeight);
            int last = Math.Min(items.Count, first + MaxVisibleRows + 1);
            for (int i = first; i < last; i++)
            {
                var itemY = contentArea.Y + i * itemHeight - _scroller.Offset;
                bool isSelected = _owner._selectedIndices.Contains(i);
                bool isHighlighted = i == _highlightedIndex;

                if (isHighlighted)
                    // Surface3, not Surface2: the dropdown sits on SurfaceOverlay (== Surface2 in dark
                    // mode), so a Surface2 hover fill would be invisible against it. Painted first so a
                    // checked+highlighted row shows the hover step BENEATH the translucent selection fill.
                    ctx.FillRectangle(contentArea.X, itemY, w - reserve, itemHeight, tokens.Surface3);
                if (isSelected)
                    ctx.FillRectangle(contentArea.X, itemY, w - reserve, itemHeight, tokens.SelectionFill);

                // Check indicator
                float checkX = contentArea.X + padding;
                float checkY = itemY + (itemHeight - checkSize) / 2f;

                if (isSelected)
                {
                    ctx.FillRoundedRect(checkX, checkY, checkSize, checkSize, checkRadius, tokens.Primary.Base);
                    // Primary.Foreground, not a raw white literal: bright accents (Amber, Lime) resolve a
                    // near-black on-color, so a hardcoded white glyph would vanish against them (§M H1).
                    var glyphColor = tokens.Primary.Foreground;
                    float scale = checkSize / 18f;
                    ctx.DrawLine(checkX + 4 * scale, checkY + 9 * scale, checkX + 7 * scale, checkY + 12 * scale, glyphColor, 2f);
                    ctx.DrawLine(
                        checkX + 7 * scale,
                        checkY + 12 * scale,
                        checkX + 13 * scale,
                        checkY + 6 * scale,
                        glyphColor,
                        2f
                    );
                }
                else
                {
                    ctx.FillRoundedRectWithBorder(
                        checkX,
                        checkY,
                        checkSize,
                        checkSize,
                        checkRadius,
                        tokens.Surface1,
                        // BorderHover, not Border: the dropdown sits on SurfaceOverlay, and Border is
                        // within a few steps of it in dark mode (invisible outline).
                        tokens.BorderHover,
                        1f
                    );
                }

                // Text
                float textX = checkX + checkSize + tokens.SpacingSm;
                ThemeRenderer.Instance.DrawText(
                    ctx,
                    items[i],
                    tokens.Foreground,
                    textX,
                    itemY,
                    w - (textX - contentArea.X) - reserve,
                    itemHeight,
                    tokens.FontSizeMd,
                    tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1
                );
            }

            if (MaxScroll > 0)
            {
                _scrollbarTrack = new Layout.Rectangle(
                    contentArea.X + w - ScrollbarPainter.StripWidth,
                    contentArea.Y,
                    ScrollbarPainter.StripWidth,
                    contentArea.Height
                );
                _scrollbar.Paint(ctx, _scrollbarTrack, _scroller.Offset, items.Count * itemHeight, VisibleHeight, tokens);
                if (_scrollbar.IsAnimating || _scroller.IsAnimating)
                    Invalidate();
            }
        }

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            _suppressClick = false;
            base.OnMouseDown(button, x, y);
            if (button != MouseButton.Left)
                return;

            if (
                _scrollbar.BeginDrag(_scrollbarTrack, x, y, _scroller.Offset, _owner._items.Count * ItemHeight, VisibleHeight)
                is int offset
            )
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
                _scroller.SnapTo(
                    Math.Clamp(
                        _scrollbar.DragTo(_scrollbarTrack, x, y, _owner._items.Count * ItemHeight, VisibleHeight),
                        0,
                        MaxScroll
                    )
                );
                Invalidate();
                return;
            }

            bool hoverChanged = MaxScroll > 0 ? _scrollbar.UpdateHover(_scrollbarTrack, x, y) : _scrollbar.ClearHover();
            if (hoverChanged)
                Invalidate();
            if (_scrollbar.IsHovered)
                return;

            var itemHeight = ItemHeight;
            var index = Math.Clamp((y + _scroller.Offset) / itemHeight, 0, _owner._items.Count - 1);

            if (index != _highlightedIndex)
            {
                _highlightedIndex = index;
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
            }
        }

        protected internal override void OnMouseLeave()
        {
            base.OnMouseLeave();
            if (_scrollbar.ClearHover())
                Invalidate();
        }

        protected internal override void OnClick()
        {
            if (_suppressClick)
            {
                _suppressClick = false;
                return;
            }

            base.OnClick();
            ToggleHighlighted();
        }

        public override Size MeasureOverride(Size available)
        {
            // _owner.Width is 0 until arranged; the dropdown is measured during Popover.Open
            // (before arrange), so fall back to the offered width to avoid collapsing to 0.
            // The window is capped at MaxVisibleRows; longer lists scroll.
            return new Size(_owner.Width > 0 ? _owner.Width : available.Width, VisibleHeight);
        }
    }
}
