namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

internal sealed partial class ShapeContent
{
    [ThemeExempt("task marker geometry in graph units, not themed chrome")]
    private const float TaskMarkerSize = 14f;

    [ThemeExempt("marker placement offsets in graph units — geometry, not themed spacing")]
    partial void PaintBpmnActivityDecorations(IDrawingContext ctx, float w, float h, ResolvedStyle style)
    {
        switch (_node.Shape)
        {
            case GraphShape.BpmnTask:
                PaintTaskMarker(ctx, style);
                break;
            case GraphShape.BpmnSubProcess:
                PaintTaskMarker(ctx, style);
                PaintBoxedPlus(
                    ctx,
                    (w - BpmnSubProcessGeometry.MarkerSize) / 2f,
                    h - BpmnSubProcessGeometry.MarkerSize - ShapeMath.LabelPad / 2f,
                    BpmnSubProcessGeometry.MarkerSize,
                    style
                );
                break;
            case GraphShape.BpmnPool:
                PaintBand(ctx, h, BpmnPoolGeometry.BandWidth, style);
                break;
            case GraphShape.BpmnLane:
                PaintBand(ctx, h, BpmnLaneGeometry.BandWidth, style);
                break;
        }
    }

    [ThemeExempt("marker inset and icon stroke width in graph units — geometry, not themed spacing")]
    private void PaintTaskMarker(IDrawingContext ctx, ResolvedStyle style)
    {
        var marker = _node.ShapeData?.TaskMarker ?? BpmnTaskMarker.None;
        if (marker == BpmnTaskMarker.None)
            return;

        if (marker == BpmnTaskMarker.SubProcess)
        {
            PaintBoxedPlus(ctx, ShapeMath.LabelPad, ShapeMath.LabelPad, TaskMarkerSize - 2f, style);
            return;
        }

        var icon = marker switch
        {
            BpmnTaskMarker.User => IconKind.User,
            BpmnTaskMarker.Service => IconKind.Settings,
            _ => IconKind.FileCode,
        };
        IconPainter.Stroke(ctx, icon, ShapeMath.LabelPad, ShapeMath.LabelPad, TaskMarkerSize, style.Stroke, 1.5f);
    }

    [ThemeExempt("plus-glyph proportions of the marker box — geometry, not themed spacing")]
    private static void PaintBoxedPlus(IDrawingContext ctx, float x, float y, float size, ResolvedStyle style)
    {
        ctx.DrawRectangle(x, y, size, size, style.Stroke, style.StrokeWidth);
        ctx.DrawLine(x + size * 0.25f, y + size / 2f, x + size * 0.75f, y + size / 2f, style.Stroke, style.StrokeWidth);
        ctx.DrawLine(x + size / 2f, y + size * 0.25f, x + size / 2f, y + size * 0.75f, style.Stroke, style.StrokeWidth);
    }

    /// <summary>The title band: a divider the full height, and the first compartment line drawn
    /// rotated a quarter turn so it reads bottom-to-top like every BPMN tool.</summary>
    [ThemeExempt("a quarter-turn rotation and one-pixel text slack — geometry, not themed spacing")]
    private void PaintBand(IDrawingContext ctx, float h, float bandWidth, ResolvedStyle style)
    {
        ctx.DrawLine(bandWidth, 0f, bandWidth, h, style.Stroke, style.StrokeWidth);

        string title = _node.ShapeData?.Compartments is { Count: > 0 } c && c[0].Count > 0 ? c[0][0] : "";
        if (title.Length == 0)
            return;

        float size = Tokens.FontSizeCaption;
        var (tw, th) = ctx.MeasureText(title, Tokens.FontFamily, size, 0);
        // Ops post-multiply in world space, so a rotation must be bracketed by translations to and
        // from the pivot's WORLD point or it spins the text about the window origin — the same
        // pivot dance NodeGraph.OnPaintContent does for the viewport zoom.
        var (px, py) = ctx.TransformPoint(bandWidth / 2f, h / 2f);
        uint state = ctx.SaveState();
        ctx.Translate(-px, -py);
        ctx.Rotate(-90f);
        ctx.Translate(px, py);
        ctx.DrawText(
            title,
            Tokens.FontFamily,
            size,
            0,
            style.TextColor,
            bandWidth / 2f - tw / 2f,
            h / 2f - th / 2f,
            tw + 1f,
            th + 1f
        );
        ctx.RestoreState(state);
    }
}
