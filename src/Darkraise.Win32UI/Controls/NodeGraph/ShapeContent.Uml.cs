namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

internal sealed partial class ShapeContent
{
    [ThemeExempt("compartment text metrics in graph units, not themed chrome")]
    private const float CompartmentLineHeight = 16f;

    partial void PaintFamilyDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style)
    {
        switch (_node.Shape)
        {
            case GraphShape.UmlClass:
                PaintCompartments(ctx, w, h, UmlClassGeometry.NameStrip, style);
                break;
            case GraphShape.UmlInterface:
                PaintStereotype(ctx, w, "«interface»", style);
                PaintCompartments(ctx, w, h, UmlInterfaceGeometry.NameStrip, style);
                break;
            case GraphShape.UmlComponent:
                PaintComponentTabs(ctx, h, style);
                break;
            case GraphShape.UmlNote:
                PaintNoteFold(ctx, w, style);
                break;
        }

        PaintBpmnDecorations(ctx, geometry, w, h, style);
    }

    /// <summary>Implemented by the BPMN partial; empty until it exists.</summary>
    partial void PaintBpmnDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style);

    [ThemeExempt("one-pixel text measurement slack and half-pad offsets — text geometry, not themed spacing")]
    private void PaintStereotype(IDrawingContext ctx, float w, string text, ResolvedStyle style)
    {
        string shown = _node.ShapeData?.Stereotype is { Length: > 0 } custom ? $"«{custom}»" : text;
        float size = Tokens.FontSizeCaption;
        var (tw, th) = ctx.MeasureText(shown, Tokens.FontFamily, size, 0);
        ctx.DrawText(
            shown,
            Tokens.FontFamily,
            size,
            0,
            style.TextColor,
            (w - tw) / 2f,
            ShapeMath.LabelPad / 2f,
            tw + 1f,
            th + 1f
        );
    }

    /// <summary>Divider under the name, then each compartment's lines with a divider between compartments.</summary>
    [ThemeExempt("one-pixel text measurement slack and half-pad offsets — text geometry, not themed spacing")]
    private void PaintCompartments(IDrawingContext ctx, float w, float h, float nameStrip, ResolvedStyle style)
    {
        ctx.DrawLine(0f, nameStrip, w, nameStrip, style.Stroke, style.StrokeWidth);
        var compartments = _node.ShapeData?.Compartments ?? [];
        float y = nameStrip + ShapeMath.LabelPad / 2f;
        float size = Tokens.FontSizeCaption;

        for (int c = 0; c < compartments.Count; c++)
        {
            if (c > 0)
                ctx.DrawLine(0f, y - ShapeMath.LabelPad / 2f, w, y - ShapeMath.LabelPad / 2f, style.Stroke, style.StrokeWidth);

            foreach (string line in compartments[c])
            {
                if (y + CompartmentLineHeight > h)
                    return;
                var (tw, th) = ctx.MeasureText(line, Tokens.FontFamily, size, 0);
                ctx.DrawText(line, Tokens.FontFamily, size, 0, style.TextColor, ShapeMath.LabelPad, y, tw + 1f, th + 1f);
                y += CompartmentLineHeight;
            }

            y += ShapeMath.LabelPad;
        }
    }

    [ThemeExempt("tab placement fractions of the node height — geometry, not themed spacing")]
    private static void PaintComponentTabs(IDrawingContext ctx, float h, ResolvedStyle style)
    {
        float tw = UmlComponentGeometry.TabWidth;
        float th = UmlComponentGeometry.TabHeight;
        foreach (float y in new[] { h * 0.3f, h * 0.55f })
        {
            ctx.FillRectangle(-tw / 2f, y, tw, th, style.Fill);
            ctx.DrawRectangle(-tw / 2f, y, tw, th, style.Stroke, style.StrokeWidth);
        }
    }

    private static void PaintNoteFold(IDrawingContext ctx, float w, ResolvedStyle style)
    {
        float f = UmlNoteGeometry.Fold;
        using var fold = ctx.CreatePath();
        fold.MoveTo(w - f, 0f);
        fold.LineTo(w - f, f);
        fold.LineTo(w, f);
        ctx.StrokePath(fold, style.Stroke, style.StrokeWidth);
    }
}
