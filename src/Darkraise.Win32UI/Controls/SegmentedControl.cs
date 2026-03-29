namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A row of mutually exclusive items inside a rounded border.
/// Supports selection, hover, and icons.
/// </summary>
public class SegmentedControl : Control
{
    public SegmentedControl() { Cursor = CursorType.Hand; Focusable = true; UsesBoxModel = true; }

    private readonly List<string> _items = [];
    private readonly List<IconKind?> _icons = [];
    private int _selectedIndex = -1;
    private int _hoveredIndex = -1;

    public IList<string> Items => _items;

    /// <summary>Filled: Surface1 track with Primary accent fill. Outlined: transparent track with border only.</summary>
    public SegmentedVariant Variant { get; set; } = SegmentedVariant.Filled;

    /// <summary>Size: Sm (28px), Md (36px), Lg (44px).</summary>
    public Theming.FontSize SizeVariant { get; set; } = Theming.FontSize.Md;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_selectedIndex == value) return;
            _selectedIndex = value;
            SelectionChanged?.Invoke(value);
            Invalidate();
        }
    }

    public string? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _items.Count
        ? _items[_selectedIndex] : null;

    public event Action<int>? SelectionChanged;

    public void AddItem(string text, IconKind? icon = null)
    {
        _items.Add(text);
        _icons.Add(icon);
    }

    private int GetSegmentHeight() => SizeVariant switch
    {
        Theming.FontSize.Sm => Tokens.ControlHeightSm,
        Theming.FontSize.Lg => Tokens.ControlHeightLg,
        _ => Tokens.ControlHeight,
    };

    private float GetFontSize() => SizeVariant switch
    {
        Theming.FontSize.Sm => Tokens.FontSizeSm,
        Theming.FontSize.Lg => Tokens.FontSizeLg,
        _ => Tokens.FontSizeMd,
    };

    // ── Box model ──

    protected override BoxStyle ComputeBoxStyle() => new()
    {
        FocusRing = IsFocused ? FocusRing.Default(Tokens) : null,
    };

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        PaintSegments(ctx, contentArea.Width, contentArea.Height);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        // HWND fallback: paint directly
        var style = CurrentBoxStyle;
        var w = e.ClipBounds.Width;
        var h = e.ClipBounds.Height;

        PaintSegments(e.Context, w, h);

        // Focus ring
        if (style.FocusRing is { } ring)
        {
            var radius = (float)Tokens.RadiusMd;
            e.Context.DrawRoundedRect(-ring.Offset, -ring.Offset,
                w + ring.Offset * 2, h + ring.Offset * 2,
                radius + ring.Offset, ring.Color, ring.Width);
        }
    }

    private void PaintSegments(IDrawingContext ctx, int w, int h)
    {
        if (_items.Count == 0) return;

        var fw = (float)w;
        var fh = (float)h;
        var segH = fh;
        var radius = (float)Tokens.RadiusMd;
        var fontSize = GetFontSize();
        var segW = fw / _items.Count;
        bool isFilled = Variant == SegmentedVariant.Filled;
        var trackBg = isFilled ? Tokens.Surface1 : GetInheritedBackground();

        // Shared clip path for rounded track clipping
        using var trackClip = ctx.CreatePath();
        trackClip.AddRoundedRect(0, 0, fw, segH, radius);

        // 1) Fill background
        ctx.FillRoundedRect(0, 0, fw, segH, radius, trackBg);

        // 2) Fill selected/hovered segments
        for (int i = 0; i < _items.Count; i++)
        {
            float x = i * segW;
            bool isFirst = i == 0;
            bool isLast = i == _items.Count - 1;
            bool isSel = i == _selectedIndex;
            bool isHov = i == _hoveredIndex && !isSel;
            if (isSel || isHov)
            {
                var fillColor = isFilled
                    ? (isSel ? Tokens.Primary.Base : Tokens.Surface3)
                    : (isSel ? Tokens.Surface2 : Tokens.Surface1);
                if (isFilled)
                {
                    // Filled variant should behave like a web segmented control:
                    // the active segment fills the full height, and the outer rounded
                    // track clips the corners so top/bottom edges stay crisp.
                    var fillState = ctx.SaveState();
                    ctx.SetClipPath(trackClip);
                    ctx.FillRectangle(x, 0, segW, segH, fillColor);
                    ctx.RestoreState(fillState);
                }
                else
                {
                    float inset = 1f;
                    float fx = x + inset;
                    float fy = inset;
                    float fwSeg = segW - inset;
                    float fhSeg = segH - inset * 2;
                    float fr = Math.Max(radius - inset, 0);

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
        }

        // 3) Redraw outer border ON TOP to cover corner overflow from segment fills
        ctx.DrawRoundedRect(0, 0, fw, segH, radius, Tokens.Border);

        // 3a) Filled variant: let the selected segment visually meet the top/bottom edge
        // by repainting those border rows with the segment fill color, clipped to the
        // outer rounded track. This avoids the "shorter by 1px" appearance.
        if (isFilled)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                bool isSel = i == _selectedIndex;
                bool isHov = i == _hoveredIndex && !isSel;
                if (!isSel && !isHov)
                    continue;

                float x = i * segW;
                var fillColor = isSel ? Tokens.Primary.Base : Tokens.Surface3;

                var edgeState = ctx.SaveState();
                ctx.SetClipPath(trackClip);
                ctx.FillRectangle(x, 0, segW, 1, fillColor);
                ctx.FillRectangle(x, segH - 1, segW, 1, fillColor);
                ctx.RestoreState(edgeState);
            }
        }

        // 3b) Outlined variant: accent border around selected segment (fill-based for crisp edges)
        if (!isFilled && _selectedIndex >= 0 && _selectedIndex < _items.Count)
        {
            float sx = _selectedIndex * segW;
            bool isFirst = _selectedIndex == 0;
            bool isLast = _selectedIndex == _items.Count - 1;
            float bw = 1f;
            float ir = Math.Max(radius - bw, 0);
            var accentColor = Tokens.Primary.Base;
            var innerColor = Tokens.Surface2; // matches the selected fill color

            if (isFirst && isLast)
            {
                ctx.FillRoundedRectWithBorder(0, 0, fw, segH, radius, innerColor, accentColor, bw);
            }
            else if (isFirst)
            {
                // Accent outer, then inner cut-out
                ctx.FillRoundedRectSides(0, 0, segW + bw, segH, radius, accentColor, roundLeft: true, roundRight: false);
                ctx.FillRoundedRectSides(bw, bw, segW - bw, segH - bw * 2, ir, innerColor, roundLeft: true, roundRight: false);
            }
            else if (isLast)
            {
                ctx.FillRoundedRectSides(sx - bw, 0, segW + bw, segH, radius, accentColor, roundLeft: false, roundRight: true);
                ctx.FillRoundedRectSides(sx, bw, segW - bw, segH - bw * 2, ir, innerColor, roundLeft: false, roundRight: true);
            }
            else
            {
                // Middle: simple rect border
                ctx.FillRectangle(sx - bw, 0, segW + bw * 2, segH, accentColor);
                ctx.FillRectangle(sx, bw, segW, segH - bw * 2, innerColor);
            }
        }

        // 4) Separators and content
        for (int i = 0; i < _items.Count; i++)
        {
            float x = i * segW;
            bool isSelected = i == _selectedIndex;

            // Separator (skip adjacent to selected)
            if (i > 0 && i != _selectedIndex && i - 1 != _selectedIndex)
                ctx.FillRectangle(x, 2, 1, segH - 4, Tokens.Border);

            // Text color: Filled selected = white-on-accent. Outlined selected = accent text.
            var textColor = isSelected
                ? (isFilled ? Tokens.Primary.Foreground : Tokens.Primary.Base)
                : Tokens.Foreground;

            // Icon + text
            var iconKind = i < _icons.Count ? _icons[i] : null;
            if (iconKind.HasValue && !string.IsNullOrEmpty(_items[i]))
            {
                // Icon + text side by side
                float iconSize = fontSize + 2;
                float totalItemW = iconSize + 4 + _items[i].Length * fontSize * 0.6f;
                float startX = x + (segW - totalItemW) / 2;
                DrawIconAt(ctx, iconKind.Value, startX, (segH - iconSize) / 2, iconSize, textColor, 2f);
                Renderer.DrawText(ctx, _items[i], textColor,
                    (int)(startX + iconSize + 4), 0, (int)segW, h,
                    fontSize, Tokens.FontWeightMedium, hAlign: 0, vAlign: 1);
            }
            else if (iconKind.HasValue)
            {
                // Icon only
                float iconSize = fontSize + 2;
                DrawIconAt(ctx, iconKind.Value,
                    x + (segW - iconSize) / 2, (segH - iconSize) / 2, iconSize, textColor, 2f);
            }
            else
            {
                // Text only
                Renderer.DrawText(ctx, _items[i], textColor,
                    (int)x, 0, (int)segW, h,
                    fontSize, isSelected ? Tokens.FontWeightMedium : Tokens.FontWeightNormal,
                    hAlign: 1, vAlign: 1);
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
        if (_items.Count == 0) return;

        int segW = Width / _items.Count;
        int newHover = segW > 0 ? Math.Clamp(x / segW, 0, _items.Count - 1) : -1;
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

    protected internal override void OnGotFocus() { base.OnGotFocus(); InvalidateBoxStyle(); }
    protected internal override void OnLostFocus() { base.OnLostFocus(); InvalidateBoxStyle(); }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    public override Size MeasureOverride(Size available)
    {
        var segH = GetSegmentHeight();
        if (HasExplicitWidth)
            return new Size(Width, HasExplicitHeight ? Height : segH);

        var fontSize = GetFontSize();
        int totalW = 0;
        foreach (var item in _items)
            totalW += (int)(item.Length * fontSize * 0.7f) + Tokens.SpacingLg * 2;

        return new Size(Math.Min(totalW, available.Width), HasExplicitHeight ? Height : segH);
    }

    private static void DrawIconAt(IDrawingContext ctx, IconKind kind, float x, float y, float size, Color color, float strokeWidth)
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null) return;

        var scale = size / 24f;
        var state = ctx.SaveState();
        ctx.Translate(x, y);
        ctx.Scale(scale, scale);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData);
        ctx.StrokePath(path, color, strokeWidth / scale,
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound);

        ctx.RestoreState(state);
    }
}
