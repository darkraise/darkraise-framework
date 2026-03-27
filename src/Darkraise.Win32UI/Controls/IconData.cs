namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

internal static class IconData
{
    public static void DrawIcon(IntPtr graphics, IconKind kind, float x, float y, float size, int argb, float strokeThickness)
    {
        var scale = size / 24f;

        var state = GdiPlusRenderer.SaveState(graphics);
        NativeMethods.GdipTranslateWorldTransform(graphics, x, y, 0);
        NativeMethods.GdipScaleWorldTransform(graphics, scale, scale, 0);

        DrawIconPaths(graphics, kind, argb, strokeThickness / scale);

        GdiPlusRenderer.RestoreState(graphics, state);
    }

    private static void DrawIconPaths(IntPtr graphics, IconKind kind, int argb, float sw)
    {
        switch (kind)
        {
            case IconKind.Check:
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 4f, 12f, 9f, 17f);
                    NativeMethods.GdipAddPathLine(path, 9f, 17f, 20f, 7f);
                });
                break;

            case IconKind.X:
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 6f, 6f, 18f, 18f));
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 18f, 6f, 6f, 18f));
                break;

            case IconKind.Close:
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 6f, 6f, 18f, 18f));
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 18f, 6f, 6f, 18f));
                break;

            case IconKind.Plus:
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 12f, 5f, 12f, 19f));
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 5f, 12f, 19f, 12f));
                break;

            case IconKind.Minus:
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 5f, 12f, 19f, 12f));
                break;

            case IconKind.ChevronLeft:
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 15f, 5f, 8f, 12f);
                    NativeMethods.GdipAddPathLine(path, 8f, 12f, 15f, 19f);
                });
                break;

            case IconKind.ChevronRight:
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 9f, 5f, 16f, 12f);
                    NativeMethods.GdipAddPathLine(path, 16f, 12f, 9f, 19f);
                });
                break;

            case IconKind.ChevronUp:
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 5f, 15f, 12f, 8f);
                    NativeMethods.GdipAddPathLine(path, 12f, 8f, 19f, 15f);
                });
                break;

            case IconKind.ChevronDown:
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 5f, 9f, 12f, 16f);
                    NativeMethods.GdipAddPathLine(path, 12f, 16f, 19f, 9f);
                });
                break;

            case IconKind.ArrowLeft:
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 19f, 12f, 5f, 12f));
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 12f, 5f, 5f, 12f);
                    NativeMethods.GdipAddPathLine(path, 5f, 12f, 12f, 19f);
                });
                break;

            case IconKind.ArrowRight:
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 5f, 12f, 19f, 12f));
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 12f, 5f, 19f, 12f);
                    NativeMethods.GdipAddPathLine(path, 19f, 12f, 12f, 19f);
                });
                break;

            case IconKind.ArrowUp:
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 12f, 19f, 12f, 5f));
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 5f, 12f, 12f, 5f);
                    NativeMethods.GdipAddPathLine(path, 12f, 5f, 19f, 12f);
                });
                break;

            case IconKind.ArrowDown:
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 12f, 5f, 12f, 19f));
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 5f, 12f, 12f, 19f);
                    NativeMethods.GdipAddPathLine(path, 12f, 19f, 19f, 12f);
                });
                break;

            case IconKind.Search:
                // Circle (magnifying glass lens)
                DrawStrokeEllipse(graphics, argb, sw, 3f, 3f, 13f, 13f);
                // Handle (diagonal line from circle edge to corner)
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 14.5f, 14.5f, 20f, 20f));
                break;

            case IconKind.Home:
                // Roof: triangle
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 3f, 12f, 12f, 3f);
                    NativeMethods.GdipAddPathLine(path, 12f, 3f, 21f, 12f);
                });
                // Body: three walls
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 5f, 10f, 5f, 20f);
                    NativeMethods.GdipAddPathLine(path, 5f, 20f, 19f, 20f);
                    NativeMethods.GdipAddPathLine(path, 19f, 20f, 19f, 10f);
                });
                break;

            case IconKind.Trash:
                // Lid
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 3f, 6f, 21f, 6f));
                // Handle on lid
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 9f, 3f, 9f, 6f);
                    NativeMethods.GdipStartPathFigure(path);
                    NativeMethods.GdipAddPathLine(path, 15f, 3f, 15f, 6f);
                    NativeMethods.GdipStartPathFigure(path);
                    NativeMethods.GdipAddPathLine(path, 9f, 3f, 15f, 3f);
                });
                // Body (tapered)
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 5f, 6f, 6f, 20f);
                    NativeMethods.GdipAddPathLine(path, 6f, 20f, 18f, 20f);
                    NativeMethods.GdipAddPathLine(path, 18f, 20f, 19f, 6f);
                });
                // Vertical lines inside
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 10f, 10f, 10f, 17f));
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 14f, 10f, 14f, 17f));
                break;

            case IconKind.Edit:
                // Pencil body (diagonal line)
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 17f, 3f, 3f, 17f);
                    NativeMethods.GdipAddPathLine(path, 3f, 17f, 3f, 21f);
                    NativeMethods.GdipAddPathLine(path, 3f, 21f, 7f, 21f);
                    NativeMethods.GdipAddPathLine(path, 7f, 21f, 21f, 7f);
                });
                // Pencil tip line
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 14f, 6f, 18f, 10f));
                break;

            case IconKind.Save:
                // Outer rectangle (floppy disk)
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 5f, 3f, 19f, 3f);
                    NativeMethods.GdipAddPathLine(path, 19f, 3f, 21f, 5f);
                    NativeMethods.GdipAddPathLine(path, 21f, 5f, 21f, 21f);
                    NativeMethods.GdipAddPathLine(path, 21f, 21f, 3f, 21f);
                    NativeMethods.GdipAddPathLine(path, 3f, 21f, 3f, 3f);
                    NativeMethods.GdipClosePathFigure(path);
                });
                // Top notch (label area)
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 7f, 3f, 7f, 8f);
                    NativeMethods.GdipAddPathLine(path, 7f, 8f, 17f, 8f);
                    NativeMethods.GdipAddPathLine(path, 17f, 8f, 17f, 3f);
                });
                // Bottom area (disk slot)
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 7f, 14f, 7f, 21f);
                    NativeMethods.GdipStartPathFigure(path);
                    NativeMethods.GdipAddPathLine(path, 17f, 14f, 17f, 21f);
                    NativeMethods.GdipStartPathFigure(path);
                    NativeMethods.GdipAddPathLine(path, 7f, 14f, 17f, 14f);
                });
                break;

            case IconKind.Settings:
                // Central circle
                DrawStrokeEllipse(graphics, argb, sw, 8f, 8f, 8f, 8f);
                // 8 radiating tick marks around the circle
                DrawGearTicks(graphics, argb, sw);
                break;

            case IconKind.Heart:
                DrawFilledPath(graphics, argb, path =>
                {
                    // Left arc
                    NativeMethods.GdipAddPathArc(path, 2f, 3f, 9f, 9f, 135f, 195f);
                    // Right arc
                    NativeMethods.GdipAddPathArc(path, 13f, 3f, 9f, 9f, 210f, 195f);
                    // Bottom point
                    NativeMethods.GdipAddPathLine(path, 12f, 21f, 12f, 21f);
                    NativeMethods.GdipClosePathFigure(path);
                });
                break;

            case IconKind.Star:
                DrawFilledPath(graphics, argb, path =>
                {
                    var points = GetStarPoints(12f, 12f, 10f, 4.5f, 5);
                    NativeMethods.GdipAddPathPolygon(path, points, points.Length / 2);
                });
                break;

            case IconKind.User:
                // Head (circle)
                DrawStrokeEllipse(graphics, argb, sw, 8f, 2f, 8f, 8f);
                // Shoulders (arc)
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathArc(path, 3f, 13f, 18f, 14f, 200f, 140f));
                break;

            case IconKind.Menu:
                // Three horizontal lines
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 4f, 6f, 20f, 6f));
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 4f, 12f, 20f, 12f));
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 4f, 18f, 20f, 18f));
                break;

            case IconKind.LoaderCircle:
                // 270-degree arc (open at top for spinner effect)
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathArc(path, 3f, 3f, 18f, 18f, -90f, 270f));
                break;

            case IconKind.Info:
                // Outer circle
                DrawStrokeEllipse(graphics, argb, sw, 2f, 2f, 20f, 20f);
                // Dot above
                DrawFilledPath(graphics, argb, path =>
                    NativeMethods.GdipAddPathEllipse(path, 11f, 7f, 2f, 2f));
                // Vertical stroke of "i"
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 12f, 11f, 12f, 17f));
                break;

            case IconKind.Warning:
                // Triangle outline
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 12f, 2f, 22f, 20f);
                    NativeMethods.GdipAddPathLine(path, 22f, 20f, 2f, 20f);
                    NativeMethods.GdipClosePathFigure(path);
                });
                // Exclamation mark
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 12f, 9f, 12f, 14f));
                DrawFilledPath(graphics, argb, path =>
                    NativeMethods.GdipAddPathEllipse(path, 11f, 16f, 2f, 2f));
                break;

            case IconKind.Error:
                // Outer circle
                DrawStrokeEllipse(graphics, argb, sw, 2f, 2f, 20f, 20f);
                // X inside
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 8f, 8f, 16f, 16f));
                DrawStrokePath(graphics, argb, sw, path =>
                    NativeMethods.GdipAddPathLine(path, 16f, 8f, 8f, 16f));
                break;

            case IconKind.CheckCircle:
                // Outer circle
                DrawStrokeEllipse(graphics, argb, sw, 2f, 2f, 20f, 20f);
                // Checkmark inside
                DrawStrokePath(graphics, argb, sw, path =>
                {
                    NativeMethods.GdipAddPathLine(path, 7f, 12f, 10f, 15f);
                    NativeMethods.GdipAddPathLine(path, 10f, 15f, 17f, 8f);
                });
                break;
        }
    }

    // ── Helpers ──

    private static void DrawStrokePath(IntPtr graphics, int argb, float strokeWidth, Action<IntPtr> buildPath)
    {
        NativeMethods.GdipCreatePath(0, out var path);
        buildPath(path);

        NativeMethods.GdipCreatePen1(argb, strokeWidth, NativeConstants.UnitPixel, out var pen);
        NativeMethods.GdipSetPenLineCap197819(pen, NativeConstants.LineCapRound, NativeConstants.LineCapRound, NativeConstants.DashCapRound);
        NativeMethods.GdipSetPenLineJoin(pen, NativeConstants.LineJoinRound);

        NativeMethods.GdipDrawPath(graphics, pen, path);
        NativeMethods.GdipDeletePen(pen);
        NativeMethods.GdipDeletePath(path);
    }

    private static void DrawStrokeEllipse(IntPtr graphics, int argb, float strokeWidth, float x, float y, float w, float h)
    {
        NativeMethods.GdipCreatePen1(argb, strokeWidth, NativeConstants.UnitPixel, out var pen);
        NativeMethods.GdipDrawEllipse(graphics, pen, x, y, w, h);
        NativeMethods.GdipDeletePen(pen);
    }

    private static void DrawFilledPath(IntPtr graphics, int argb, Action<IntPtr> buildPath)
    {
        NativeMethods.GdipCreatePath(0, out var path);
        buildPath(path);

        NativeMethods.GdipCreateSolidFill(argb, out var brush);
        NativeMethods.GdipFillPath(graphics, brush, path);
        NativeMethods.GdipDeleteBrush(brush);
        NativeMethods.GdipDeletePath(path);
    }

    private static void DrawGearTicks(IntPtr graphics, int argb, float sw)
    {
        const float cx = 12f, cy = 12f;
        const float inner = 8.5f, outer = 11f;

        for (int i = 0; i < 8; i++)
        {
            double angle = i * Math.PI / 4.0;
            float x1 = cx + inner * (float)Math.Cos(angle);
            float y1 = cy + inner * (float)Math.Sin(angle);
            float x2 = cx + outer * (float)Math.Cos(angle);
            float y2 = cy + outer * (float)Math.Sin(angle);

            DrawStrokePath(graphics, argb, sw, path =>
                NativeMethods.GdipAddPathLine(path, x1, y1, x2, y2));
        }
    }

    private static float[] GetStarPoints(float cx, float cy, float outerR, float innerR, int points)
    {
        int total = points * 2;
        var coords = new float[total * 2];

        for (int i = 0; i < total; i++)
        {
            double angle = Math.PI / 2.0 * -1.0 + i * Math.PI / points;
            float r = (i % 2 == 0) ? outerR : innerR;
            coords[i * 2] = cx + r * (float)Math.Cos(angle);
            coords[i * 2 + 1] = cy + r * (float)Math.Sin(angle);
        }

        return coords;
    }
}
