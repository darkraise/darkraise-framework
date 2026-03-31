namespace Darkraise.Win32UI.Legacy.Graphics;

using Darkraise.Win32UI.Legacy.Core;

/// <summary>
/// <see cref="IPathBuilder"/> implementation backed by a GDI+ <c>GraphicsPath</c>.
/// </summary>
internal sealed class GdiPlusPathBuilder : IPathBuilder
{
    public IntPtr NativeHandle { get; private set; }
    private float _currentX, _currentY;

    public GdiPlusPathBuilder()
    {
        NativeMethods.GdipCreatePath(0, out var path); // FillModeAlternate
        NativeHandle = path;
    }

    // ── Cursor movement ──

    public void MoveTo(float x, float y)
    {
        NativeMethods.GdipStartPathFigure(NativeHandle);
        // Track position in managed state — the first LineTo/ArcTo/BezierTo establishes
        // the figure start in GDI+. No degenerate zero-length line needed.
        _currentX = x;
        _currentY = y;
    }

    public void LineTo(float x, float y)
    {
        NativeMethods.GdipAddPathLine(NativeHandle, _currentX, _currentY, x, y);
        _currentX = x;
        _currentY = y;
    }

    // ── Curves ──

    public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle)
    {
        NativeMethods.GdipAddPathArc(NativeHandle, x, y, w, h, startAngle, sweepAngle);
        // Approximate the endpoint of the arc for current-point tracking
        float endAngle = (startAngle + sweepAngle) * MathF.PI / 180f;
        _currentX = x + w / 2f + w / 2f * MathF.Cos(endAngle);
        _currentY = y + h / 2f + h / 2f * MathF.Sin(endAngle);
    }

    public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y)
    {
        NativeMethods.GdipAddPathBezier(NativeHandle, _currentX, _currentY, cx1, cy1, cx2, cy2, x, y);
        _currentX = x;
        _currentY = y;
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
