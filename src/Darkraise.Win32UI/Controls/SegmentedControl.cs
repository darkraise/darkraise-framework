namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A row or column of mutually exclusive items inside a rounded border.
/// Supports selection, hover, icons, and horizontal/vertical orientation.
/// </summary>
public class SegmentedControl : Control
{
    public SegmentedControl()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<string> _items = [];
    private readonly List<IconKind?> _icons = [];
    private int _selectedIndex = -1;
    private int _hoveredIndex = -1;

    public IList<string> Items => _items;

    /// <summary>Filled: Surface1 track with Primary accent fill. Outlined: transparent track with border only.</summary>
    public SegmentedVariant Variant { get; set; } = SegmentedVariant.Filled;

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

    public void AddItem(string text, IconKind? icon = null)
    {
        _items.Add(text);
        _icons.Add(icon);
    }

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
        PaintSegments(ctx, contentArea.Width, contentArea.Height);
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
        var trackBg = isFilled ? Tokens.Surface1 : GetInheritedBackground();

        float segW = isVertical ? fw : fw / _items.Count;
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

            var fillColor = isFilled
                ? (isSel ? Tokens.Primary.Base : Tokens.Surface3)
                : (isSel ? Tokens.Surface2 : Tokens.Surface1);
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
                float x = i * segW;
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
        if (!isFilled && _selectedIndex >= 0 && _selectedIndex < _items.Count)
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
                float sx = _selectedIndex * segW;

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

        // 4) Separators and content
        for (int i = 0; i < _items.Count; i++)
        {
            bool isSelected = i == _selectedIndex;

            // Separator (skip adjacent to selected)
            if (i > 0 && i != _selectedIndex && i - 1 != _selectedIndex)
            {
                if (isVertical)
                    ctx.FillRectangle(2, i * segH, segW - 4, 1, Tokens.Border);
                else
                    ctx.FillRectangle(i * segW, 2, 1, segH - 4, Tokens.Border);
            }

            var textColor = isSelected ? (isFilled ? Tokens.Primary.Foreground : Tokens.Primary.Base) : Tokens.Foreground;

            float cellX = isVertical ? 0 : i * segW;
            float cellY = isVertical ? i * segH : 0;
            float cellW = segW;
            float cellH = segH;

            var iconKind = i < _icons.Count ? _icons[i] : null;
            if (iconKind.HasValue && !string.IsNullOrEmpty(_items[i]))
            {
                float iconSize = fontSize + 2;
                float totalItemW = iconSize + 4 + Renderer.MeasureText(_items[i], fontSize).Width;
                float startX = cellX + (cellW - totalItemW) / 2;
                DrawIconAt(ctx, iconKind.Value, startX, cellY + (cellH - iconSize) / 2, iconSize, textColor, 2f);
                Renderer.DrawText(
                    ctx,
                    _items[i],
                    textColor,
                    (int)(startX + iconSize + 4),
                    (int)cellY,
                    (int)cellW,
                    (int)cellH,
                    fontSize,
                    Tokens.FontWeightMedium,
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
                Renderer.DrawText(
                    ctx,
                    _items[i],
                    textColor,
                    (int)cellX,
                    (int)cellY,
                    (int)cellW,
                    (int)cellH,
                    fontSize,
                    isSelected ? Tokens.FontWeightMedium : Tokens.FontWeightNormal,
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

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_items.Count == 0)
            return;

        int newHover;
        if (Orientation == Orientation.Vertical)
        {
            int segH = Height / _items.Count;
            newHover = segH > 0 ? Math.Clamp(y / segH, 0, _items.Count - 1) : -1;
        }
        else
        {
            int segW = Width / _items.Count;
            newHover = segW > 0 ? Math.Clamp(x / segW, 0, _items.Count - 1) : -1;
        }

        if (newHover != _hoveredIndex)
        {
            _hoveredIndex = newHover;
            Invalidate();
        }
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _hoveredIndex = -1;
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

    public override Size MeasureOverride(Size available)
    {
        var segSize = GetSegmentHeight();
        var fontSize = GetFontSize();

        if (Orientation == Orientation.Vertical)
        {
            int totalH = segSize * _items.Count;
            int measuredW = 0;
            foreach (var item in _items)
                measuredW = Math.Max(measuredW, (int)(item.Length * fontSize * 0.7f) + Tokens.SpacingLg * 2);

            return new Size(HasExplicitWidth ? Width : measuredW, HasExplicitHeight ? Height : totalH);
        }

        if (HasExplicitWidth)
            return new Size(Width, HasExplicitHeight ? Height : segSize);

        int totalW = 0;
        foreach (var item in _items)
            totalW += (int)(item.Length * fontSize * 0.7f) + Tokens.SpacingLg * 2;

        return new Size(Math.Min(totalW, available.Width), HasExplicitHeight ? Height : segSize);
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
        ctx.StrokePath(path, color, strokeWidth, lineCap: NativeConstants.LineCapRound, lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }
}
