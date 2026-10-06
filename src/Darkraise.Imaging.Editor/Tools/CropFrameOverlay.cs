using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Tools;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The crop frame's chrome — a 50% dim outside the frame, a white border, rule-of-thirds lines and
/// eight handles — drawn by both the editor's crop tool and Develop's (spec §3.5), in DIPs.
/// </summary>
internal static class CropFrameOverlay
{
    internal const float HandleSizeDip = 7f;

    internal static void Paint(IDrawingContext dc, RectD canvas, RectD frame)
    {
        DrawDim(dc, canvas, frame);
        dc.DrawRectangle(
            (float)frame.X,
            (float)frame.Y,
            (float)frame.Width,
            (float)frame.Height,
            new Color(255, 255, 255),
            1f
        );
        DrawThirds(dc, frame);
        foreach (var centre in TransformHandles.Positions(frame).Values)
        {
            float x = (float)(centre.X - (HandleSizeDip / 2));
            float y = (float)(centre.Y - (HandleSizeDip / 2));
            dc.FillRectangle(x, y, HandleSizeDip, HandleSizeDip, new Color(255, 255, 255));
            dc.DrawRectangle(x, y, HandleSizeDip, HandleSizeDip, new Color(0, 0, 0), 1f);
        }
    }

    internal static RectD Project(RectD documentRect, CanvasViewState view, double scale)
    {
        var topLeft = view.DocumentToScreen(new PointD(documentRect.X, documentRect.Y));
        var bottomRight = view.DocumentToScreen(
            new PointD(documentRect.X + documentRect.Width, documentRect.Y + documentRect.Height)
        );
        return new RectD(
            topLeft.X / scale,
            topLeft.Y / scale,
            (bottomRight.X - topLeft.X) / scale,
            (bottomRight.Y - topLeft.Y) / scale
        );
    }

    internal static PointD ProjectPoint(PointD document, CanvasViewState view, double scale)
    {
        var screen = view.DocumentToScreen(document);
        return new PointD(screen.X / scale, screen.Y / scale);
    }

    internal static void DrawStraightenLine(IDrawingContext dc, PointD start, PointD end)
    {
        float x1 = (float)start.X,
            y1 = (float)start.Y,
            x2 = (float)end.X,
            y2 = (float)end.Y;
        // The same black-under-white double stroke the marquee and lasso ants already use (Marquee's own
        // comment: reads as the same kind of thing on light and dark pictures alike), rather than a
        // one-off color invented just for this line.
        dc.DrawLine(x1, y1, x2, y2, new Color(0, 0, 0), 1f);
        dc.DrawLine(
            x1,
            y1,
            x2,
            y2,
            new Color(255, 255, 255),
            1f,
            DashStyle.Dash(AntsModel.DashLength, AntsModel.GapLength)
        );
    }

    private static void DrawDim(IDrawingContext dc, RectD canvas, RectD rect)
    {
        var dim = new Color(0, 0, 0, 128);
        double top = rect.Y - canvas.Y;
        if (top > 0)
            dc.FillRectangle(
                (float)canvas.X,
                (float)canvas.Y,
                (float)canvas.Width,
                (float)top,
                dim
            );

        double bottom = canvas.Y + canvas.Height - (rect.Y + rect.Height);
        if (bottom > 0)
            dc.FillRectangle(
                (float)canvas.X,
                (float)(rect.Y + rect.Height),
                (float)canvas.Width,
                (float)bottom,
                dim
            );

        double left = rect.X - canvas.X;
        if (left > 0)
            dc.FillRectangle((float)canvas.X, (float)rect.Y, (float)left, (float)rect.Height, dim);

        double right = canvas.X + canvas.Width - (rect.X + rect.Width);
        if (right > 0)
            dc.FillRectangle(
                (float)(rect.X + rect.Width),
                (float)rect.Y,
                (float)right,
                (float)rect.Height,
                dim
            );
    }

    private static void DrawThirds(IDrawingContext dc, RectD rect)
    {
        var color = new Color(255, 255, 255, 160);
        double x1 = rect.X + (rect.Width / 3);
        double x2 = rect.X + (rect.Width * 2 / 3);
        double y1 = rect.Y + (rect.Height / 3);
        double y2 = rect.Y + (rect.Height * 2 / 3);
        double top = rect.Y,
            bottom = rect.Y + rect.Height,
            left = rect.X,
            right = rect.X + rect.Width;

        dc.DrawLine((float)x1, (float)top, (float)x1, (float)bottom, color, 1f);
        dc.DrawLine((float)x2, (float)top, (float)x2, (float)bottom, color, 1f);
        dc.DrawLine((float)left, (float)y1, (float)right, (float)y1, color, 1f);
        dc.DrawLine((float)left, (float)y2, (float)right, (float)y2, color, 1f);
    }
}
