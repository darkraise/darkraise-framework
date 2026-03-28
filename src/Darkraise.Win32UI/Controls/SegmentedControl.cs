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
    public SegmentedControl() { Cursor = CursorType.Hand; Focusable = true; }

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

    protected internal override void OnPaint(PaintEventArgs e)
    {
        if (_items.Count == 0) return;

        var w = (float)e.ClipBounds.Width;
        var h = (float)e.ClipBounds.Height;
        var segH = h;
        var radius = (float)Tokens.RadiusMd;
        var fontSize = GetFontSize();
        var segW = w / _items.Count;
        bool isFilled = Variant == SegmentedVariant.Filled;
        var trackBg = isFilled ? Tokens.Surface1 : GetInheritedBackground();

        // Shared clip path for rounded track clipping
        using var trackClip = e.Context.CreatePath();
        trackClip.AddRoundedRect(0, 0, w, segH, radius);

        // 1) Fill background
        e.Context.FillRoundedRect(0, 0, w, segH, radius, trackBg);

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
                    var fillState = e.Context.SaveState();
                    e.Context.SetClipPath(trackClip);
                    e.Context.FillRectangle(x, 0, segW, segH, fillColor);
                    e.Context.RestoreState(fillState);
                }
                else
                {
                    float inset = 1f;
                    float fx = x + inset;
                    float fy = inset;
                    float fw = segW - inset;
                    float fh = segH - inset * 2;
                    float fr = Math.Max(radius - inset, 0);

                    if (isFirst && isLast)
                        e.Context.FillRoundedRectSides(fx, fy, fw - inset, fh, fr, fillColor, roundLeft: true, roundRight: true);
                    else if (isFirst)
                        e.Context.FillRoundedRectSides(fx, fy, fw, fh, fr, fillColor, roundLeft: true, roundRight: false);
                    else if (isLast)
                        e.Context.FillRoundedRectSides(x, fy, fw, fh, fr, fillColor, roundLeft: false, roundRight: true);
                    else
                        e.Context.FillRectangle(x, fy, segW, fh, fillColor);
                }
            }
        }

        // 3) Redraw outer border ON TOP to cover corner overflow from segment fills
        e.Context.DrawRoundedRect(0, 0, w, segH, radius, Tokens.Border);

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

                var edgeState = e.Context.SaveState();
                e.Context.SetClipPath(trackClip);
                e.Context.FillRectangle(x, 0, segW, 1, fillColor);
                e.Context.FillRectangle(x, segH - 1, segW, 1, fillColor);
                e.Context.RestoreState(edgeState);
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
                e.Context.FillRoundedRectWithBorder(0, 0, w, segH, radius, innerColor, accentColor, bw);
            }
            else if (isFirst)
            {
                // Accent outer, then inner cut-out
                e.Context.FillRoundedRectSides(0, 0, segW + bw, segH, radius, accentColor, roundLeft: true, roundRight: false);
                e.Context.FillRoundedRectSides(bw, bw, segW - bw, segH - bw * 2, ir, innerColor, roundLeft: true, roundRight: false);
            }
            else if (isLast)
            {
                e.Context.FillRoundedRectSides(sx - bw, 0, segW + bw, segH, radius, accentColor, roundLeft: false, roundRight: true);
                e.Context.FillRoundedRectSides(sx, bw, segW - bw, segH - bw * 2, ir, innerColor, roundLeft: false, roundRight: true);
            }
            else
            {
                // Middle: simple rect border
                e.Context.FillRectangle(sx - bw, 0, segW + bw * 2, segH, accentColor);
                e.Context.FillRectangle(sx, bw, segW, segH - bw * 2, innerColor);
            }
        }

        // 4) Separators and content
        for (int i = 0; i < _items.Count; i++)
        {
            float x = i * segW;
            bool isSelected = i == _selectedIndex;

            // Separator (skip adjacent to selected)
            if (i > 0 && i != _selectedIndex && i - 1 != _selectedIndex)
                e.Context.FillRectangle(x, 2, 1, segH - 4, Tokens.Border);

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
                DrawIconAt(e.Context, iconKind.Value, startX, (segH - iconSize) / 2, iconSize, textColor, 2f);
                Renderer.DrawText(e.Context, _items[i], textColor,
                    startX + iconSize + 4, 0, segW, segH,
                    fontSize, Tokens.FontWeightMedium, hAlign: 0, vAlign: 1);
            }
            else if (iconKind.HasValue)
            {
                // Icon only
                float iconSize = fontSize + 2;
                DrawIconAt(e.Context, iconKind.Value,
                    x + (segW - iconSize) / 2, (segH - iconSize) / 2, iconSize, textColor, 2f);
            }
            else
            {
                // Text only
                Renderer.DrawText(e.Context, _items[i], textColor,
                    x, 0, segW, segH,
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
