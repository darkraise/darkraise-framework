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

    // Empty like ComboBox/CascadeSelect: a default cannot name the consumer's decision
    // (selection.md "Placeholder names the decision"), so no copy ships in the control.
    public string Placeholder { get; set; } = "";
    public bool IsOpen => _popover?.IsOpen ?? false;

    private int _maxVisibleItems = 8;

    /// <summary>
    /// Rows shown before the dropdown caps its height and scrolls (mouse wheel, scrollbar drag).
    /// Defaults to 8; naming mirrors <see cref="DropdownMenu.MaxVisibleItems"/>. Changing it while the
    /// dropdown is open re-measures the live popup so the new cap takes effect immediately.
    /// </summary>
    public int MaxVisibleItems
    {
        get => _maxVisibleItems;
        set
        {
            if (_maxVisibleItems == value)
                return;
            _maxVisibleItems = value;
            _popover?.SyncContentSize();
        }
    }

    public event Action<IReadOnlySet<int>>? SelectionChanged;

    private bool _hasError;

    /// <summary>
    /// selection.md MultiSelect trigger states ("as ComboBox"): Invalid = <c>Destructive</c> 1px
    /// border (outranking focus/hover) + destructive keyboard halo. The message renders in the
    /// wrapping <see cref="Field"/>, never inside the trigger.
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
    private readonly BusySpinner _busySpinner = new();

    /// <summary>
    /// selection.md MultiSelect Busy row ("Chevron → 16px Spinner; skeleton rows if open"): the
    /// trigger keeps focus and ignores input — open keys, chip keys, and chip-remove clicks.
    /// <see cref="Control.Enabled"/> is untouched — busy is a distinct state from disabled.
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
                BusySpinner.Start(this);
            }
            else
            {
                BusySpinner.Stop(this);
                // Stop() drops this control's ONE continuous registration — re-arm it when the
                // chevron tween still has frames left, or it would freeze mid-rotation.
                if (_chevron.IsAnimating)
                    OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
            }
            Invalidate();
            _list?.Invalidate();
        }
    }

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
        if (_isBusy)
            return; // input ignored (§6 Busy row) — skipping base also keeps the Popover's trigger-click closed
        EnsurePopover();
        base.OnClick();
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left || _isBusy)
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
            _hasError ? Tokens.Destructive.Base
            : IsOpen ? Tokens.BorderFocus
            : IsFocused ? Tokens.BorderFocus
            : IsHovered ? Tokens.ControlBorderHover
            : Tokens.ControlBorder;
        return new BoxStyle
        {
            Background = Tokens.Surface1,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible
                ? _hasError
                    ? FocusRing.ForColorSet(Tokens, Tokens.Destructive)
                    : FocusRing.Default(Tokens)
                : null,
        };
    }

    // ── Paint ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var padding = Tokens.SpacingSm;

        // Dropdown chevron — rotates from down (closed) to up (open); while busy the same slot
        // holds the 16px spinner instead (selection.md Busy row), in the chevron's own muted ink.
        float iconSize = 16f;
        float iconX = contentArea.X + w - padding - 2 - iconSize;
        float iconY = contentArea.Y + (h - iconSize) / 2f;
        if (_isBusy)
        {
            var slot = new Layout.Rectangle((int)iconX, (int)iconY, (int)iconSize, (int)iconSize);
            _busySpinner.Paint(ctx, slot, Tokens.ForegroundMuted);
        }
        else
        {
            IconPainter.Stroke(
                ctx,
                IconKind.ChevronDown,
                iconX,
                iconY,
                iconSize,
                Tokens.ForegroundMuted,
                rotationDeg: _chevron.Current
            );
        }

        float areaLeft = contentArea.X + padding;
        float areaRight = iconX - padding;

        _removeHitAreas.Clear();
        _tagHitAreas.Clear();

        if (_selectedIndices.Count == 0)
        {
            if (!string.IsNullOrEmpty(Placeholder))
            {
                ThemeRenderer.DrawText(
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
        float tagGap = Tokens.SpacingXs; // selection.md:280: "SpacingXs gap between chips"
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
            var textSize = ThemeRenderer.MeasureText(text, tagFontSize);
            float tagW = tagPadLeft + textSize.Width + tagPadRight + removeW + tagPadRight;

            // Check if this tag fits; if not, draw overflow badge
            float remaining = sorted.Count - drawn;
            if (remaining > 1)
            {
                var overflowText = $"+{(int)remaining - 1}";
                float overflowW = tagPadLeft + ThemeRenderer.MeasureText(overflowText, tagFontSize).Width + tagPadLeft;
                if (curX + tagW + tagGap + overflowW > areaRight)
                {
                    // Draw overflow badge
                    ctx.FillRoundedRect(curX, tagY, overflowW, tagH, tagRadius, Tokens.Surface3);
                    ThemeRenderer.DrawText(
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
                float overflowW = tagPadLeft + ThemeRenderer.MeasureText(overflowText, tagFontSize).Width + tagPadLeft;
                ctx.FillRoundedRect(curX, tagY, overflowW, tagH, tagRadius, Tokens.Surface3);
                ThemeRenderer.DrawText(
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

            // S-17: the keyboard chip cursor — §6 ring + halo on the focused chip.
            if (drawn == _focusedChip)
            {
                var chipRing = FocusRing.Default(Tokens);
                VisualTreeRenderer.PaintFocusRingAt(
                    ctx,
                    curX,
                    tagY,
                    tagW,
                    tagH,
                    new CornerRadius(tagRadius),
                    chipRing,
                    chipRing.Width
                );
            }

            // Tag text
            ThemeRenderer.DrawText(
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

    /// <summary>Create the lazy popover and mark it HWND-free so keyboard-open tests never leak a
    /// real popup window (the 756f486 ghost-HWND class).</summary>
    internal Popover EnsureHwndFreePopoverForTest()
    {
        EnsurePopover();
        _popover!.HwndFreeOpenForTest = true;
        return _popover;
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        ClearChipFocus();
        InvalidateBoxStyle();
    }

    // ── Chip focus model (S-17, selection.md MultiSelect keyboard) ──
    // "Left/Right move a focus ring across chips, Delete or Backspace removes the focused chip,
    // Backspace with no chip focused removes the last chip." Position indexes the ORDERED
    // selection (the paint order); -1 = no chip focused (the field owns the caret).

    private int _focusedChip = -1;

    internal int FocusedChipForTest => _focusedChip;

    private void ClearChipFocus()
    {
        if (_focusedChip < 0)
            return;
        _focusedChip = -1;
        Invalidate();
    }

    private bool HandleChipKey(int keyCode)
    {
        var order = _selectedIndices.Order().ToList();
        switch (keyCode)
        {
            case 0x25: // VK_LEFT — enter the chip row from its right end, then walk left
                if (order.Count == 0)
                    return false;
                _focusedChip = _focusedChip < 0 ? order.Count - 1 : Math.Max(_focusedChip - 1, 0);
                Invalidate();
                return true;
            case 0x27: // VK_RIGHT — walk right; stepping past the last chip returns to the field
                if (_focusedChip < 0)
                    return false;
                if (_focusedChip >= order.Count - 1)
                    ClearChipFocus();
                else
                {
                    _focusedChip++;
                    Invalidate();
                }
                return true;
            case 0x2E: // VK_DELETE — removes the focused chip only
            case 0x08: // VK_BACK — focused chip, else the LAST chip
                if (_focusedChip >= 0 && _focusedChip < order.Count)
                {
                    Deselect(order[_focusedChip]);
                    // §10 focus-neighbor rule: the next chip slides into the freed position;
                    // deleting the last chip focuses the new last; none left clears.
                    _focusedChip = _selectedIndices.Count == 0 ? -1 : Math.Min(_focusedChip, _selectedIndices.Count - 1);
                    Invalidate();
                    return true;
                }
                if (keyCode == 0x08 && order.Count > 0)
                {
                    Deselect(order[^1]);
                    return true;
                }
                return false;
        }
        return false;
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        if (_isBusy)
            return false; // §6 Busy row: input ignored (open keys, chip keys, list nav) — focus stays

        if (HandleChipKey(keyCode))
            return true;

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
            case 0x24: // VK_HOME — first list row while open (ComboBox parity)
                if (IsOpen)
                {
                    _list?.MoveHighlight(-_items.Count);
                    return true;
                }
                return false;
            case 0x23: // VK_END — last list row while open
                if (IsOpen)
                {
                    _list?.MoveHighlight(_items.Count);
                    return true;
                }
                return false;
            case 0x73: // VK_F4 — toggles the popup (ComboBox parity)
                EnsurePopover();
                _popover!.IsOpen = !IsOpen;
                return true;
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
            // VK_ESCAPE: no local branch — InputRouter's owner-scoped overlay stack closes the
            // dropdown Popover before this ever runs (see InputRouter.HandleEscape).
        }
        return false;
    }

    // ── Measure ──

    public override Size MeasureOverride(Size available)
    {
        var h = HasExplicitHeight ? AuthoredHeight : Tokens.ControlHeight;
        var w = HasExplicitWidth ? AuthoredWidth : Math.Min(200, available.Width);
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
            ContentPadding = Popover.NoContentPadding,
            DismissOnTriggerClick = false,
        };
        _popover.Opened += () =>
        {
            _list.ArmScrollToSelection(); // the list outlives each open, so re-arm it every time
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
        bool chevronActive = _chevron.Tick(deltaMs);
        if (_isBusy)
        {
            // The spinner owns the registration while busy (it never settles); the chevron tween
            // still ticks above so an open/close mid-busy doesn't freeze it.
            _busySpinner.OnFrameTick(deltaMs);
            return;
        }
        if (!chevronActive)
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        // Visual-node controls have no HWND to trigger registration earlier — lazily register the
        // first time OwnerWindow/FrameScheduler become available (Button's busy hook).
        if (_isBusy)
            BusySpinner.Start(this);
    }

    protected override void OnDisposing()
    {
        BusySpinner.Stop(this);
        base.OnDisposing();
    }

    internal MultiSelectList CreateDropdownListForTest() => new(this);

    /// <summary>The live dropdown list once the popover exists — the instance reused across opens.</summary>
    internal MultiSelectList? DropdownListForTest => _list;

    /// <summary>
    /// Route the dropdown's opens through <see cref="Popover.HwndFreeOpenForTest"/>, so a test can drive the
    /// real click→open pipeline (which fires <c>Opened</c>) without a thread-affine popup HWND.
    /// </summary>
    internal Popover EnableHwndFreeDropdownForTest()
    {
        EnsurePopover();
        _popover!.HwndFreeOpenForTest = true;
        return _popover;
    }

    // ── Dropdown list content ──

    internal class MultiSelectList : Control, IScrollable, IFrameTickable
    {
        private const int SkeletonRowCount = 3;
        private readonly MultiSelect _owner;
        private int _highlightedIndex;
        private readonly SmoothScroller _scroller = new();
        private bool _scrolledToSelection;
        private bool _suppressClick;
        private readonly ScrollbarPainter _scrollbar = new();
        private Layout.Rectangle _scrollbarTrack;

        internal int ScrollOffsetForTest => _scroller.Offset;
        internal bool IsScrollAnimatingForTest => _scroller.IsAnimating;

        /// <summary>Re-arm the scroll-to-selection the next paint performs.</summary>
        internal void ArmScrollToSelection() => _scrolledToSelection = false;

        public MultiSelectList(MultiSelect owner)
        {
            _owner = owner;
            Cursor = CursorType.Hand;
        }

        private static int ItemHeight => Math.Max(1, ThemeManager.Current.ControlHeight);
        private int VisibleHeight => Math.Min(_owner._items.Count, _owner.MaxVisibleItems) * ItemHeight;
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

        // Mouse-wheel scrolling for lists taller than MaxVisibleItems (routed by the Popover).
        bool IScrollable.HandleScroll(int delta, bool horizontal)
        {
            if (horizontal || MaxScroll <= 0 || _scrollbar.IsDragging)
                return false;
            // Scaled in floating point, not integer-divided: a sub-detent delta (every precision
            // touchpad sends them) would floor to a zero-pixel step, and a zero step makes HandleScroll
            // report the wheel unconsumed, so the Window routes past this control instead of scrolling it.
            int scrollAmount = (int)((double)delta / NativeConstants.WHEEL_DELTA * ItemHeight * 3);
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
            if (_owner._isBusy)
                return; // skeleton rows are not options — nothing to toggle
            if (_highlightedIndex >= 0 && _highlightedIndex < _owner._items.Count)
            {
                _owner.Toggle(_highlightedIndex);
                Invalidate();
            }
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
        {
            var tokens = ThemeManager.Current;
            var w = contentArea.Width;
            var itemHeight = ItemHeight;
            var padding = tokens.SpacingSm + 2;
            var items = _owner._items;
            float checkSize = tokens.SpacingLg + 2;
            float checkRadius = tokens.RadiusSm;

            if (_owner._isBusy)
            {
                // selection.md Busy row: STATIC skeleton rows (no pulse, no FrameScheduler
                // registration) — the CascadeLevelRows lazy-branch recipe, ComboBoxList parity.
                for (int i = 0; i < SkeletonRowCount; i++)
                {
                    float barH = tokens.FontSizeSm; // a bar stands in for one line of option text
                    float barY = contentArea.Y + i * itemHeight + (itemHeight - barH) / 2f;
                    float barW = Math.Max(tokens.SpacingLg, w - padding * 2 - tokens.Cell);
                    ctx.FillRoundedRect(contentArea.X + padding, barY, barW, barH, tokens.RadiusSm, tokens.Surface3);
                }
                return;
            }

            // On the first paint of each open, scroll so the first checked item is in view.
            if (!_scrolledToSelection)
            {
                if (_owner._selectedIndices.Count > 0)
                    EnsureVisible(_owner._selectedIndices.Min());
                _scrolledToSelection = true;
            }

            int reserve = MaxScroll > 0 ? ScrollbarPainter.StripWidth : 0;

            // Render only the visible window (the list scrolls when it exceeds MaxVisibleItems). RowWindow
            // returns an INCLUSIVE last; +1 converts to this loop's exclusive bound (Math.Min re-clamps to
            // count, since RowWindow itself never clamps against it — see RowWindow.Compute's doc comment).
            (int first, int lastVisible) = RowWindow.Compute(_scroller.Offset, VisibleHeight, itemHeight, items.Count);
            int last = Math.Min(items.Count, lastVisible + 1);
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
                ThemeRenderer.DrawText(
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
            // The window is capped at MaxVisibleItems; longer lists scroll. A busy dropdown must
            // fit its skeleton rows even when the items have not arrived yet.
            int height = _owner._isBusy ? Math.Max(VisibleHeight, SkeletonRowCount * ItemHeight) : VisibleHeight;
            return new Size(_owner.Width > 0 ? _owner.Width : available.Width, height);
        }
    }
}
