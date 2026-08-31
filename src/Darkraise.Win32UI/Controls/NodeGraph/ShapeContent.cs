namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The content control of a <c>"shape"</c> node. Paints the geometry's outline with the node's
/// resolved style, then the shape-specific decorations, then the label. Passive: the host owns
/// hit-testing, selection and drag, so this control must not claim the pointer.
/// <para/>
/// Selection is painted here rather than by the host's card border, because a diamond or a circle
/// selected with a rectangular border reads as a different, larger object.
/// </summary>
internal sealed partial class ShapeContent : Control
{
    [ThemeExempt("outline geometry in graph units, not themed chrome")]
    private const float DefaultStrokeWidth = 1.5f;

    [ThemeExempt("outline geometry in graph units, not themed chrome")]
    private const float SelectionStrokeWidth = 2f;

    private readonly GraphNode _node;

    private ShapeContent(GraphNode node)
    {
        _node = node;
        IsHitTestVisible = false;
        IsVisualNode = true;
    }

    internal static ShapeContent For(GraphNode node) => new(node);

    private IShapeGeometry Geometry => ShapeGeometryRegistry.For(_node.Shape ?? GraphShape.Rectangle);

    public override Size MeasureOverride(Size available)
    {
        var size = Geometry.DefaultSize;
        return new Size((int)MathF.Round(size.Width), (int)MathF.Round(size.Height));
    }

    /// <summary>Everything a paint pass needs from the style, with theme fallbacks applied once.</summary>
    internal readonly record struct ResolvedStyle(
        Color Fill,
        Color Stroke,
        float StrokeWidth,
        DashStyle Dash,
        float CornerRadius,
        Color TextColor,
        float FontSize
    );

    internal ResolvedStyle Resolve()
    {
        var style = _node.Style;
        return new ResolvedStyle(
            style.Fill ?? Tokens.Surface2,
            style.Stroke ?? Tokens.Border,
            style.StrokeWidth ?? DefaultStrokeWidth,
            GraphDashStyles.Resolve(style.Dash, style.CustomDash),
            style.CornerRadius ?? Tokens.RadiusMd,
            style.TextColor ?? Tokens.Foreground,
            style.FontSize ?? Tokens.FontSizeBody
        );
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        float w = area.Width;
        float h = area.Height;
        var geometry = Geometry;
        var style = Resolve();
        bool paintsOutline = _node.Shape != GraphShape.Text;

        // Edges paint beneath every node host, so a filled container would hide the flows drawn
        // across it. A pool or lane therefore fills only when the author asks for a colour.
        bool paintsFill =
            _node.ShowBackground
            && (_node.Shape is not (GraphShape.BpmnPool or GraphShape.BpmnLane) || _node.Style.Fill is not null);

        if (paintsOutline)
        {
            using var outline = ctx.CreatePath();
            geometry.Outline(outline, w, h, style.CornerRadius);
            if (paintsFill)
                ctx.FillPath(outline, style.Fill);
            if (!_node.ShowBackground)
            {
                if (_node.Hovered && !_node.Selected)
                    ctx.StrokePath(outline, Tokens.BorderHover, style.StrokeWidth);
            }
            else if (style.Dash.Equals(DashStyle.Solid))
                ctx.StrokePath(outline, style.Stroke, style.StrokeWidth);
            else
                ctx.StrokePath(outline, style.Stroke, style.StrokeWidth, style.Dash);

            if (_node.Selected)
                ctx.StrokePath(outline, Tokens.Primary.Base, SelectionStrokeWidth);
        }

        PaintDecorations(ctx, geometry, w, h, style);
        PaintLabel(ctx, geometry, w, h, style);
    }

    /// <summary>Shape-specific extras — compartments, folded corners, BPMN glyphs. The basic set
    /// has only the sticky note's fold; later shape families extend this in their own partial.</summary>
    private void PaintDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style)
    {
        if (_node.Shape == GraphShape.StickyNote)
        {
            float f = StickyNoteGeometry.Fold;
            using var fold = ctx.CreatePath();
            fold.MoveTo(w - f, h);
            fold.LineTo(w - f, h - f);
            fold.LineTo(w, h - f);
            ctx.StrokePath(fold, style.Stroke, style.StrokeWidth);
        }

        PaintFamilyDecorations(ctx, geometry, w, h, style);
    }

    /// <summary>Implemented by the UML and BPMN partials; empty until they exist.</summary>
    partial void PaintFamilyDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style);

    [ThemeExempt("one-pixel text measurement slack, not themed spacing")]
    private void PaintLabel(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style)
    {
        string label = _node.Label ?? "";
        if (label.Length == 0)
            return;

        // The node's owner is the only thing that can resolve an inherited placement; a shape built
        // for a node not yet in a graph falls back to its own value and then to Inside.
        var placement = _node.Owner?.ResolvedLabelPlacement(_node) ?? _node.Style.LabelPlacement ?? LabelPlacement.Inside;
        var rect = geometry.LabelRect(w, h, placement);
        var (textW, textH) = ctx.MeasureText(label, Tokens.FontFamily, style.FontSize, 0);
        string shown = textW <= rect.Width ? label : Elide(ctx, label, rect.Width, style.FontSize);
        var (shownW, _) = ctx.MeasureText(shown, Tokens.FontFamily, style.FontSize, 0);
        float x = rect.X + (rect.Width - shownW) / 2f;
        float y = rect.Y + (rect.Height - textH) / 2f;
        ctx.DrawText(shown, Tokens.FontFamily, style.FontSize, 0, style.TextColor, x, y, shownW + 1f, textH + 1f);
    }

    private static string Elide(IDrawingContext ctx, string text, float room, float fontSize)
    {
        var family = ThemeManager.Current.FontFamily;
        for (int len = text.Length - 1; len > 0; len--)
        {
            string candidate = string.Concat(text.AsSpan(0, len), "…");
            var (cw, _) = ctx.MeasureText(candidate, family, fontSize, 0);
            if (cw <= room)
                return candidate;
        }

        return "…";
    }
}
