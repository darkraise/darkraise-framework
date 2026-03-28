namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Core;

/// <summary>
/// <see cref="IPathBuilder"/> implementation backed by a GDI+ <c>GraphicsPath</c>.
/// </summary>
internal sealed class GdiPlusPathBuilder : IPathBuilder
{
    public IntPtr NativeHandle { get; private set; }

    public GdiPlusPathBuilder()
    {
        NativeMethods.GdipCreatePath(0, out var path); // FillModeAlternate
        NativeHandle = path;
    }

    // ── Cursor movement ──

    public void MoveTo(float x, float y)
    {
        // GDI+ has no explicit MoveTo. Starting a new figure positions
        // the next segment's start point at (x, y) when we add that segment.
        // We start a new figure so the previous figure's endpoint is not
        // connected to the next segment.
        NativeMethods.GdipStartPathFigure(NativeHandle);
        // Record the position by adding a degenerate line (zero length).
        // GDI+ will use this point as the figure's start.
        NativeMethods.GdipAddPathLine(NativeHandle, x, y, x, y);
    }

    public void LineTo(float x, float y)
    {
        // GDI+ AddPathLine appends from the last point in the current figure
        // when the start point matches the current point. We use a line
        // from current to target; GDI+ auto-connects to the last point.
        // Since GDI+ doesn't expose a cursor, we add a full segment and
        // rely on the path's internal tracking of the last point.
        NativeMethods.GdipAddPathLine(NativeHandle, x, y, x, y);
    }

    // ── Curves ──

    public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle)
        => NativeMethods.GdipAddPathArc(NativeHandle, x, y, w, h, startAngle, sweepAngle);

    public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y)
    {
        // GDI+ AddPathBezier requires explicit start point. Use a degenerate
        // start that connects from the last point. GDI+ auto-connects the
        // first point of the bezier to the current figure's last point when
        // they don't match, so we pass (cx1,cy1) area values and let GDI+
        // handle continuity. For SvgPathParser, the caller tracks cx/cy and
        // passes them explicitly via AddBezier, so this method is primarily
        // for direct IPathBuilder usage.
        // We add the bezier with a dummy start that GDI+ will auto-connect to.
        NativeMethods.GdipAddPathBezier(NativeHandle, cx1, cy1, cx1, cy1, cx2, cy2, x, y);
    }

    // ── Absolute segment primitives ──

    public void AddLine(float x1, float y1, float x2, float y2)
        => NativeMethods.GdipAddPathLine(NativeHandle, x1, y1, x2, y2);

    public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle)
        => NativeMethods.GdipAddPathArc(NativeHandle, x, y, w, h, startAngle, sweepAngle);

    public void AddEllipse(float x, float y, float w, float h)
        => NativeMethods.GdipAddPathEllipse(NativeHandle, x, y, w, h);

    public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2)
        => NativeMethods.GdipAddPathBezier(NativeHandle, x1, y1, cx1, cy1, cx2, cy2, x2, y2);

    // ── Figure control ──

    public void CloseFigure()
        => NativeMethods.GdipClosePathFigure(NativeHandle);

    public void StartFigure()
        => NativeMethods.GdipStartPathFigure(NativeHandle);

    public void AddRoundedRect(float x, float y, float w, float h, float radius)
        => GdiPlusRenderer.AddRoundedRectToPath(NativeHandle, x, y, w, h, radius);

    public void Dispose()
    {
        if (NativeHandle != IntPtr.Zero)
        {
            NativeMethods.GdipDeletePath(NativeHandle);
            NativeHandle = IntPtr.Zero;
        }
    }
}
