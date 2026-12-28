namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A row or column of mutually exclusive items inside a rounded border.
/// Supports selection, hover, icons, and horizontal/vertical orientation.
/// </summary>
public class SegmentedControl : Control, IAutomationFragmentSource
{
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkHome = 0x24;
    private const int VkEnd = 0x23;

    public SegmentedControl()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<string> _items = [];
    private readonly List<IconKind?> _icons = [];
    private readonly List<string?> _tooltips = [];
    private Tooltip? _tooltip;
    private int _selectedIndex = -1;
    private int _hoveredIndex = -1;
    private string[] _automationSnapshot = [];
    private int _automationGeneration;

    internal void SetHoveredIndexForTest(int index) => _hoveredIndex = index;

    public IList<string> Items => _items;

    /// <summary>
    /// Filled: Surface1 track with Primary accent fill. Outlined: transparent track with border only.
    /// Elevated: Surface1 track with an accent-filled floating selected chip and muted labels.
    /// ElevatedOutline: Elevated's floating chip, but Surface2-filled with a Primary.Base stroke
    /// instead of an accent-filled chip.
    /// </summary>
    public SegmentedVariant Variant { get; set; } = SegmentedVariant.Filled;

    // The segment fills sit INSIDE the control's own track: the Filled/Elevated/ElevatedOutline
    // variants rest their track at Surface1 (state steps must clear it), while the default
    // variant's track is the host surface itself.
    private SurfaceLevel? TrackRestFill =>
        Variant is SegmentedVariant.Filled or SegmentedVariant.Elevated or SegmentedVariant.ElevatedOutline
            ? SurfaceLevel.Surface1
            : null;

    /// <summary>Size: Sm (28px), Md (36px), Lg (44px).</summary>
    public Theming.FontSize SizeVariant { get; set; } = Theming.FontSize.Md;

    public Orientation Orientation { get; set; } = Orientation.Horizontal;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_selectedIndex == value)
                return;
            _selectedIndex = value;
            SelectionChanged?.Invoke(value);
            Invalidate();
        }
    }

    public string? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

    public event Action<int>? SelectionChanged;

    /// <summary>
    /// Appends a segment. <paramref name="tooltip"/> is what an icon-only segment needs to be
    /// readable at all — with no <paramref name="text"/> the tip IS the segment's label — but any
    /// segment may carry one.
    /// </summary>
    public void AddItem(string text, IconKind? icon = null, string? tooltip = null)
    {
        _items.Add(text);
        _icons.Add(icon);
        _tooltips.Add(tooltip);
    }

    /// <summary>
    /// Points the shared tooltip at whichever segment the cursor is over. ONE tip anchored to the
    /// control, re-texted per segment: re-assigning <see cref="Popover.Target"/> runs a full
    /// detach/attach that cancels the hover and closes the tip, so crossing between segments must
    /// touch the text only (the rule <c>SidebarItem</c> documents).
    /// </summary>
    private void SyncTooltip()
    {
        string? text = _hoveredIndex >= 0 && _hoveredIndex < _tooltips.Count ? _tooltips[_hoveredIndex] : null;
        if (string.IsNullOrEmpty(text))
        {
            if (_tooltip is not null)
                _tooltip.Target = null;
            return;
        }

        _tooltip ??= new Tooltip();
        _tooltip.Text = text;
        if (!ReferenceEquals(_tooltip.Target, this))
        {
            _tooltip.Target = this;
            _tooltip.BeginHover(); // attached under the pointer: its MouseEntered has already passed
        }
    }

    internal Tooltip? TooltipForTest => _tooltip;

    private int GetSegmentHeight() =>
        SizeVariant switch
        {
            Theming.FontSize.Sm => Tokens.ControlHeightSm,
            Theming.FontSize.Lg => Tokens.ControlHeightLg,
            _ => Tokens.ControlHeight,
        };

    private float GetFontSize() =>
        SizeVariant switch
        {
            Theming.FontSize.Sm => Tokens.FontSizeSm,
            Theming.FontSize.Lg => Tokens.FontSizeLg,
            _ => Tokens.FontSizeMd,
        };

    // ── Box model ──

    protected override BoxStyle ComputeBoxStyle() => new() { FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        // PaintSegments lays everything out from (0, 0); move that origin to the content box.
        uint state = ctx.SaveState();
        ctx.Translate(contentArea.X, contentArea.Y);
        PaintSegments(ctx, contentArea.Width, contentArea.Height);
        ctx.RestoreState(state);
    }

    private void PaintSegments(IDrawingContext ctx, int w, int h)
    {
        if (_items.Count == 0)
            return;

        bool isVertical = Orientation == Orientation.Vertical;
        var fw = (float)w;
        var fh = (float)h;
        var radius = (float)Tokens.RadiusMd;
        var fontSize = GetFontSize();
        bool isFilled = Variant == SegmentedVariant.Filled;
        bool isElevated = Variant is SegmentedVariant.Elevated or SegmentedVariant.ElevatedOutline;
        bool isElevatedOutline = Variant == SegmentedVariant.ElevatedOutline;
        // Filled and plain Elevated paint the selected label on the accent's OWN solid fill
        // (Primary.Foreground, §3.4 on-color rule); Outlined and ElevatedOutline paint the raw
        // accent as the label on a Surface2 chip fill instead, so they route through EnsureContrast.
        bool selectedTextOnAccentFill = isFilled || Variant == SegmentedVariant.Elevated;
        var trackBg = isFilled || isElevated ? Tokens.Surface1 : GetInheritedBackground();

        float[] edges = isVertical ? [0, fw] : SegmentEdges(fw, fontSize);
        float segW = fw;
        // Horizontal segments may differ in width; each drawing of one sets segW to its own.
        float At(int i)
        {
            segW = edges[i + 1] - edges[i];
            return edges[i];
        }
        float segH = isVertical ? fh / _items.Count : fh;

        // 1) Fill background, inset by the 1px border so the outer stroke at
        // step 3 owns the only outer AA edge (no stacked fill+stroke fringe).
        ctx.FillRoundedRect(1, 1, fw - 2, fh - 2, Math.Max(radius - 1, 0), trackBg);

        // 2) Fill selected/hovered segments
        for (int i = 0; i < _items.Count; i++)
        {
            bool isFirst = i == 0;
            bool isLast = i == _items.Count - 1;
            bool isSel = i == _selectedIndex;
            bool isHov = i == _hoveredIndex && !isSel;
            if (!isSel && !isHov)
                continue;
            if (isElevated)
                continue; // elevated selection/hover is drawn as a floating chip below

            // selection.md hover: "one step above the track" — resolved host-relatively with the
            // track as the rest fill (§3.1/§6), pressed one step further. Selected fills are
            // rest-state design fills and stay as authored.
            var hoverFill =
                IsPressed && isHov
                    ? Tokens.PressStepFor(HostSurface, TrackRestFill)
                    : Tokens.HoverStepFor(HostSurface, TrackRestFill);
            var fillColor = isFilled ? (isSel ? Tokens.Primary.Base : hoverFill) : (isSel ? Tokens.Surface2 : hoverFill);
            float inset = 1f;
            float fr = Math.Max(radius - inset, 0);

            if (isVertical)
            {
                float y = i * segH;
                float fx = inset;
                float fy = y + (isFirst ? inset : 0);
                float fwSeg = segW - inset * 2;
                float fhSeg = segH - (isFirst ? inset : 0) - (isLast ? inset : 0);

                if (isFirst && isLast)
                    ctx.FillRoundedRectTopBottom(fx, fy, fwSeg, fhSeg, fr, fillColor, roundTop: true, roundBottom: true);
                else if (isFirst)
                    ctx.FillRoundedRectTopBottom(fx, fy, fwSeg, fhSeg, fr, fillColor, roundTop: true, roundBottom: false);
                else if (isLast)
                    ctx.FillRoundedRectTopBottom(fx, fy, fwSeg, fhSeg, fr, fillColor, roundTop: false, roundBottom: true);
                else
                    ctx.FillRectangle(fx, y, fwSeg, segH, fillColor);
            }
            else
            {
                float x = At(i);
                float fx = x + inset;
                float fy = inset;
                float fwSeg = segW - inset;
                float fhSeg = segH - inset * 2;

                if (isFirst && isLast)
                    ctx.FillRoundedRectSides(fx, fy, fwSeg - inset, fhSeg, fr, fillColor, roundLeft: true, roundRight: true);
                else if (isFirst)
                    ctx.FillRoundedRectSides(fx, fy, fwSeg, fhSeg, fr, fillColor, roundLeft: true, roundRight: false);
                else if (isLast)
                    ctx.FillRoundedRectSides(x, fy, fwSeg, fhSeg, fr, fillColor, roundLeft: false, roundRight: true);
                else
                    ctx.FillRectangle(x, fy, segW, fhSeg, fillColor);
            }
        }

        // 3) Outer border
        ctx.DrawRoundedRect(0, 0, fw, fh, radius, Tokens.Border);

        // 3b) Outlined variant: accent border around selected segment
        if (Variant == SegmentedVariant.Outlined && _selectedIndex >= 0 && _selectedIndex < _items.Count)
        {
            bool isFirst = _selectedIndex == 0;
            bool isLast = _selectedIndex == _items.Count - 1;
            float bw = 1f;
            float ir = Math.Max(radius - bw, 0);
            var accentColor = Tokens.Primary.Base;
            var innerColor = Tokens.Surface2;

            if (isVertical)
            {
                float sy = _selectedIndex * segH;

                if (isFirst && isLast)
                {
                    ctx.FillRoundedRectWithBorder(0, 0, fw, fh, radius, innerColor, accentColor, bw);
                }
                else if (isFirst)
                {
                    ctx.FillRoundedRectTopBottom(0, 0, fw, segH + bw, radius, accentColor, roundTop: true, roundBottom: false);
                    ctx.FillRoundedRectTopBottom(
                        bw,
                        bw,
                        fw - bw * 2,
                        segH - bw,
                        ir,
                        innerColor,
                        roundTop: true,
                        roundBottom: false
                    );
                }
                else if (isLast)
                {
                    ctx.FillRoundedRectTopBottom(
                        0,
                        sy - bw,
                        fw,
                        segH + bw,
                        radius,
                        accentColor,
                        roundTop: false,
                        roundBottom: true
                    );
                    ctx.FillRoundedRectTopBottom(
                        bw,
                        sy,
                        fw - bw * 2,
                        segH - bw,
                        ir,
                        innerColor,
                        roundTop: false,
                        roundBottom: true
                    );
                }
                else
                {
                    ctx.FillRectangle(0, sy - bw, fw, segH + bw * 2, accentColor);
                    ctx.FillRectangle(bw, sy, fw - bw * 2, segH, innerColor);
                }
            }
            else
            {
                float sx = At(_selectedIndex);

                if (isFirst && isLast)
                {
                    ctx.FillRoundedRectWithBorder(0, 0, fw, fh, radius, innerColor, accentColor, bw);
                }
                else if (isFirst)
                {
                    ctx.FillRoundedRectSides(0, 0, segW + bw, fh, radius, accentColor, roundLeft: true, roundRight: false);
                    ctx.FillRoundedRectSides(bw, bw, segW - bw, fh - bw * 2, ir, innerColor, roundLeft: true, roundRight: false);
                }
                else if (isLast)
                {
                    ctx.FillRoundedRectSides(sx - bw, 0, segW + bw, fh, radius, accentColor, roundLeft: false, roundRight: true);
                    ctx.FillRoundedRectSides(sx, bw, segW - bw, fh - bw * 2, ir, innerColor, roundLeft: false, roundRight: true);
                }
                else
                {
                    ctx.FillRectangle(sx - bw, 0, segW + bw * 2, fh, accentColor);
                    ctx.FillRectangle(sx, bw, segW, fh - bw * 2, innerColor);
                }
            }
        }

        // 3c) Elevated variant: a floating accent chip inset within the selected cell (and a subtle
        // floating fill under a hovered, unselected segment) for the raised look of the design.
        // ElevatedOutline shares the same floating-chip geometry but with a Surface2 fill ringed by
        // a Primary.Base stroke instead of an accent-filled chip.
        if (isElevated)
        {
            void DrawFloatingChip(int index, Color fill, Color? stroke = null)
            {
                if (index < 0 || index >= _items.Count)
                    return;
                const float m = 2f; // small inset so the chip floats on the track
                float cellX = isVertical ? 0f : At(index);
                float cellY = isVertical ? index * segH : 0f;
                float cw = segW - m * 2;
                float ch = segH - m * 2;
                if (cw <= 0 || ch <= 0)
                    return;
                // Concentric with the track's rounded corners so the chip tracks the theme Radius axis.
                float cr = Math.Min(Math.Max(radius - m, 0), Math.Min(cw, ch) / 2f);
                if (stroke is { } strokeColor)
                    ctx.FillRoundedRectWithBorder(cellX + m, cellY + m, cw, ch, cr, fill, strokeColor);
                else
                    ctx.FillRoundedRect(cellX + m, cellY + m, cw, ch, cr, fill);
            }

            if (_hoveredIndex >= 0 && _hoveredIndex != _selectedIndex)
                DrawFloatingChip(
                    _hoveredIndex,
                    IsPressed ? Tokens.PressStepFor(HostSurface, TrackRestFill) : Tokens.HoverStepFor(HostSurface, TrackRestFill)
                );
            // The ElevatedOutline stroke is a UI-boundary mark (not text), so it's governed by the
            // §10 3:1 floor rather than the 4.5:1 text floor below — raw Primary.Base on Surface2
            // bottoms out around 2.12:1 on some palette/accent/mode combinations.
            DrawFloatingChip(
                _selectedIndex,
                isElevatedOutline ? Tokens.Surface2 : Tokens.Primary.Base,
                isElevatedOutline ? ColorHelper.EnsureContrast(Tokens.Primary.Base, Tokens.Surface2, 3.0) : null
            );
        }

        // 4) Separators and content
        for (int i = 0; i < _items.Count; i++)
        {
            bool isSelected = i == _selectedIndex;

            // Separator (skip adjacent to selected; Elevated has none — its selection is a floating chip)
            if (!isElevated && i > 0 && i != _selectedIndex && i - 1 != _selectedIndex)
            {
                if (isVertical)
                    ctx.FillRectangle(2, i * segH, segW - 4, 1, Tokens.Border);
                else
                    ctx.FillRectangle(At(i), 2, 1, segH - 4, Tokens.Border);
            }

            var textColor = isSelected
                ? (
                    selectedTextOnAccentFill
                        ? Tokens.Primary.Foreground
                        : ColorHelper.EnsureContrast(Tokens.Primary.Base, Tokens.Surface2, 4.5)
                )
                : (isElevated ? Tokens.ForegroundMuted : Tokens.Foreground);

            float cellX = isVertical ? 0 : At(i);
            float cellY = isVertical ? i * segH : 0;
            float cellW = segW;
            float cellH = segH;

            var iconKind = i < _icons.Count ? _icons[i] : null;
            if (iconKind.HasValue && !string.IsNullOrEmpty(_items[i]))
            {
                float iconSize = fontSize + 2;
                float totalItemW = iconSize + 4 + ThemeRenderer.MeasureText(_items[i], fontSize).Width;
                float startX = cellX + (cellW - totalItemW) / 2;
                DrawIconAt(ctx, iconKind.Value, startX, cellY + (cellH - iconSize) / 2, iconSize, textColor, 2f);
                ThemeRenderer.DrawText(
                    ctx,
                    _items[i],
                    textColor,
                    (int)(startX + iconSize + 4),
                    (int)cellY,
                    (int)cellW,
                    (int)cellH,
                    fontSize,
                    Tokens.FontWeightBold,
                    hAlign: 0,
                    vAlign: 1
                );
            }
            else if (iconKind.HasValue)
            {
                float iconSize = fontSize + 2;
                DrawIconAt(
                    ctx,
                    iconKind.Value,
                    cellX + (cellW - iconSize) / 2,
                    cellY + (cellH - iconSize) / 2,
                    iconSize,
                    textColor,
                    2f
                );
            }
            else
            {
                ThemeRenderer.DrawText(
                    ctx,
                    _items[i],
                    textColor,
                    (int)cellX,
                    (int)cellY,
                    (int)cellW,
                    (int)cellH,
                    fontSize,
                    isSelected ? Tokens.FontWeightBold : Tokens.FontWeightNormal,
                    hAlign: 1,
                    vAlign: 1
                );
            }
        }
    }

    protected internal override void OnClick()
    {
        if (_hoveredIndex >= 0 && _hoveredIndex < _items.Count)
            SelectedIndex = _hoveredIndex;
    }

    /// <summary>
    /// selection.md: "One tab stop. Left/Right (Up/Down vertical) move selection immediately,
    /// wrapping; Home/End jump to first/last enabled." No per-segment disable exists yet (all
    /// segments are always enabled), so there is nothing to skip — every index is a candidate.
    /// </summary>
    protected internal override bool OnKeyDown(int keyCode)
    {
        if (_items.Count == 0)
            return base.OnKeyDown(keyCode);

        bool isVertical = Orientation == Orientation.Vertical;
        int delta = keyCode switch
        {
            VkRight when !isVertical => 1,
            VkLeft when !isVertical => -1,
            VkDown when isVertical => 1,
            VkUp when isVertical => -1,
            _ => 0,
        };

        if (delta != 0)
        {
            int count = _items.Count;
            int current = _selectedIndex < 0 ? 0 : _selectedIndex;
            SelectedIndex = ((current + delta) % count + count) % count;
            return true;
        }

        if (keyCode == VkHome)
        {
            SelectedIndex = 0;
            return true;
        }

        if (keyCode == VkEnd)
        {
            SelectedIndex = _items.Count - 1;
            return true;
        }

        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_items.Count == 0)
            return;

        var box = LocalContentBox();
        int localX = x - box.X;
        int localY = y - box.Y;
        int newHover = -1;
        // The segments paint inside the content box only, so a point in the Padding or border is over none of them.
        // Inside the box, Math.Min hands the integer-division remainder at the far edge to the last segment.
        if (localX >= 0 && localX < box.Width && localY >= 0 && localY < box.Height)
        {
            if (Orientation == Orientation.Vertical)
            {
                int segH = box.Height / _items.Count;
                newHover = segH > 0 ? Math.Min(localY / segH, _items.Count - 1) : -1;
            }
            else
            {
                float[] edges = SegmentEdges(box.Width, GetFontSize());
                newHover = 0;
                while (newHover < _items.Count - 1 && localX >= edges[newHover + 1])
                    newHover++;
            }
        }

        if (newHover != _hoveredIndex)
        {
            _hoveredIndex = newHover;
            SyncTooltip();
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _hoveredIndex = -1;
        SyncTooltip();
        Invalidate();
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

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    /// <summary>
    /// Min-content width of one segment: icon + gap + the item's real text width, plus symmetric
    /// horizontal padding. Uses the same non-context text measurement as the paint pass so the
    /// reported size matches what is drawn.
    /// </summary>
    private int MeasuredItemWidth(int i, float fontSize)
    {
        float w = 0;
        bool hasText = !string.IsNullOrEmpty(_items[i]);
        var icon = i < _icons.Count ? _icons[i] : null;
        if (icon.HasValue)
            w += (fontSize + 2) + (hasText ? 4 : 0);
        if (hasText)
            w += ThemeRenderer.MeasureText(_items[i], fontSize, Tokens.FontWeightBold).Width; // the selected segment is bold
        return (int)MathF.Ceiling(w) + Tokens.SpacingMd * 2;
    }

    /// <summary>
    /// Where the horizontal segments begin, and the end of the last. They are of equal width as long as each label fits its
    /// share; in less room a longer label gets more, with the same padding round every one.
    /// </summary>
    private float[] SegmentEdges(float width, float fontSize)
    {
        int count = _items.Count;
        float[] edges = new float[count + 1];
        float padding = Tokens.SpacingMd * 2;
        bool equal = MaxItemWidth(fontSize) <= width / count + 1;
        float text = 0;
        for (int i = 0; i < count && !equal; i++)
            text += MeasuredItemWidth(i, fontSize) - padding;
        for (int i = 0; i < count; i++)
        {
            float own =
                equal ? width / count
                : text >= width ? (MeasuredItemWidth(i, fontSize) - padding) * width / text
                : MeasuredItemWidth(i, fontSize) - padding + (width - text) / count;
            edges[i + 1] = i == count - 1 ? width : edges[i] + own;
        }

        return edges;
    }

    /// <summary>Widest single item — every equal-sized segment must be at least this to avoid clipping.</summary>
    private int MaxItemWidth(float fontSize)
    {
        int max = 0;
        for (int i = 0; i < _items.Count; i++)
            max = Math.Max(max, MeasuredItemWidth(i, fontSize));
        return max;
    }

    public override Size MeasureOverride(Size available)
    {
        var segSize = GetSegmentHeight();
        var fontSize = GetFontSize();

        // Vertical: segments stack at equal height and full width, so the control must be at least as
        // wide as the widest item. Horizontal: segments share the width equally, so to keep the widest
        // label from clipping, min-content is maxItemWidth * count. Report that unclamped — a container
        // must cover its content even when the parent offers less (it overflows rather than clips).
        // An explicit Width replaces the content width on both orientations, and no height reads it.
        int itemW = HasExplicitWidth ? 0 : MaxItemWidth(fontSize);
        var content =
            Orientation == Orientation.Vertical
                ? new Size(itemW, segSize * _items.Count)
                : new Size(itemW * _items.Count, segSize);
        var box = InflateByBoxInsets(content);
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }

    // A segment can be moved but never cleared, as with a group of radio buttons, so a selection is required.
    internal override ControlElementProvider CreateAutomationProvider() =>
        new FragmentListElementProvider(this, selectionRequired: true);

    /// <summary>
    /// One ListItem per segment. <see cref="Items"/> is a live list, so a change is noticed here by comparing it with
    /// the segments last reported; a changed set takes a new generation in every key, and clients holding the old
    /// segments are told they are gone.
    /// </summary>
    IReadOnlyList<AutomationFragment> IAutomationFragmentSource.GetAutomationFragments()
    {
        if (!_items.SequenceEqual(_automationSnapshot))
        {
            _automationGeneration++;
            _automationSnapshot = [.. _items];
        }

        var box = LocalContentBox();
        var count = _items.Count;
        var vertical = Orientation == Orientation.Vertical;
        var fragments = new AutomationFragment[count];
        for (int i = 0; i < count; i++)
        {
            int index = i;
            int start = (vertical ? box.Height : box.Width) * i / count;
            int end = (vertical ? box.Height : box.Width) * (i + 1) / count;
            var bounds = vertical
                ? new Layout.Rectangle(box.X, box.Y + start, box.Width, end - start)
                : new Layout.Rectangle(box.X + start, box.Y, end - start, box.Height);
            string name = !string.IsNullOrEmpty(_items[i]) ? _items[i] : (i < _tooltips.Count ? _tooltips[i] : null) ?? "";
            fragments[i] = new AutomationFragment(
                ((_automationGeneration & 0x7FFF) << 16) | i,
                UiaProviderIds.ListItemControlType,
                name,
                bounds,
                AutomationPatterns.SelectionItem,
                Invoke: null,
                IsSelected: () => _selectedIndex == index,
                Select: () => SelectedIndex = index
            );
        }
        return fragments;
    }

    private static void DrawIconAt(
        IDrawingContext ctx,
        IconKind kind,
        float x,
        float y,
        float size,
        Color color,
        float strokeWidth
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
            IconPainter.DeviceStroke(strokeWidth, scale),
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound
        );

        ctx.RestoreState(state);
    }
}
