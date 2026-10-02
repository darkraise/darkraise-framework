namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

internal sealed partial class ShapeContent
{
    [ThemeExempt("BPMN ring geometry in graph units, not themed chrome")]
    private const float EndEventStrokeMultiplier = 3f;

    [ThemeExempt("BPMN ring geometry in graph units, not themed chrome")]
    private const float InnerRingInset = 4f;

    [ThemeExempt("BPMN glyph proportions of the node size — geometry, not themed spacing")]
    partial void PaintBpmnDecorations(IDrawingContext ctx, IShapeGeometry geometry, float w, float h, ResolvedStyle style)
    {
        switch (_node.Shape)
        {
            case GraphShape.BpmnStartEvent:
                PaintEventIcon(ctx, w, h, style);
                break;
            case GraphShape.BpmnIntermediateEvent:
                ctx.DrawEllipse(
                    InnerRingInset,
                    InnerRingInset,
                    w - InnerRingInset * 2f,
                    h - InnerRingInset * 2f,
                    style.Stroke,
                    style.StrokeWidth
                );
                PaintEventIcon(ctx, w, h, style);
                break;
            case GraphShape.BpmnEndEvent:
                // The outline was stroked at the style width; the end event's thick ring goes over it.
                ctx.DrawEllipse(0f, 0f, w, h, style.Stroke, style.StrokeWidth * EndEventStrokeMultiplier);
                PaintEventIcon(ctx, w, h, style);
                break;
            case GraphShape.BpmnExclusiveGateway:
                PaintGatewayCross(ctx, w, h, style, rotated: true);
                break;
            case GraphShape.BpmnParallelGateway:
                PaintGatewayCross(ctx, w, h, style, rotated: false);
                break;
            case GraphShape.BpmnInclusiveGateway:
                ctx.DrawEllipse(w * 0.28f, h * 0.28f, w * 0.44f, h * 0.44f, style.Stroke, style.StrokeWidth * 1.5f);
                break;
            case GraphShape.BpmnEventGateway:
                ctx.DrawEllipse(w * 0.22f, h * 0.22f, w * 0.56f, h * 0.56f, style.Stroke, style.StrokeWidth);
                ctx.DrawEllipse(w * 0.3f, h * 0.3f, w * 0.4f, h * 0.4f, style.Stroke, style.StrokeWidth);
                break;
            case GraphShape.BpmnDataObject:
            {
                float f = BpmnDataObjectGeometry.Fold;
                using var fold = ctx.CreatePath();
                fold.MoveTo(w - f, 0f);
                fold.LineTo(w - f, f);
                fold.LineTo(w, f);
                ctx.StrokePath(fold, style.Stroke, style.StrokeWidth);
                break;
            }
        }

        PaintBpmnActivityDecorations(ctx, w, h, style);
    }

    /// <summary>Tasks, sub-processes, pools and lanes — the activity partial; empty until it exists.</summary>
    partial void PaintBpmnActivityDecorations(IDrawingContext ctx, float w, float h, ResolvedStyle style);

    [ThemeExempt("icon size as a fraction of the event circle — geometry, not themed spacing")]
    private void PaintEventIcon(IDrawingContext ctx, float w, float h, ResolvedStyle style)
    {
        var kind = _node.ShapeData?.EventIcon ?? BpmnEventIcon.None;
        if (kind == BpmnEventIcon.None)
            return;

        var icon = kind switch
        {
            BpmnEventIcon.Message => IconKind.Mail,
            BpmnEventIcon.Timer => IconKind.Clock,
            _ => IconKind.AlertTriangle,
        };
        float size = MathF.Min(w, h) * 0.5f;
        IconPainter.Stroke(ctx, icon, (w - size) / 2f, (h - size) / 2f, size, style.Stroke, 1.2f);
    }

    /// <summary>An X (exclusive) or a + (parallel) filling the middle 40% of the diamond.</summary>
    [ThemeExempt("glyph proportions of the node size — geometry, not themed spacing")]
    private static void PaintGatewayCross(IDrawingContext ctx, float w, float h, ResolvedStyle style, bool rotated)
    {
        float cx = w / 2f,
            cy = h / 2f;
        float r = MathF.Min(w, h) * 0.2f;
        float width = style.StrokeWidth * 1.5f;
        if (rotated)
        {
            ctx.DrawLine(cx - r, cy - r, cx + r, cy + r, style.Stroke, width);
            ctx.DrawLine(cx - r, cy + r, cx + r, cy - r, style.Stroke, width);
        }
        else
        {
            ctx.DrawLine(cx - r, cy, cx + r, cy, style.Stroke, width);
            ctx.DrawLine(cx, cy - r, cx, cy + r, style.Stroke, width);
        }
    }
}
