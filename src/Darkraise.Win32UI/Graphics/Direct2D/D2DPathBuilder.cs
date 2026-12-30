namespace Darkraise.Win32UI.Graphics.Direct2D;

/// <summary>
/// <see cref="IPathBuilder"/> implementation backed by Direct2D path geometry.
/// </summary>
internal sealed class D2DPathBuilder : IPathBuilder
{
    private ID2D1PathGeometry? _geometry;
    private ID2D1GeometrySink? _sink;
    private bool _figureOpen;
    private float _currentX,
        _currentY;

    public D2DPathBuilder()
    {
        int hr = D2DFactoryManager.D2DFactory.CreatePathGeometry(out var geom);
        System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
        _geometry = geom;

        hr = _geometry.Open(out var sink);
        System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);
        _sink = sink;
    }

    /// <summary>The underlying geometry for D2D render target calls.</summary>
    internal ID2D1PathGeometry? Geometry => _geometry;

    /// <summary>True after Close() — geometry is finalized and reusable for multiple draw calls.</summary>
    internal bool IsClosed => _sink is null;

    /// <summary>Close the sink before rendering (must be called before FillGeometry/DrawGeometry).</summary>
    internal void Close()
    {
        if (_sink is not null)
        {
            if (_figureOpen)
            {
                // Use Open — preserves the figure as-is without connecting back to start.
                // Callers who want a closed shape must call CloseFigure() explicitly.
                // FillPath works correctly with Open figures when CloseFigure was called;
                // StrokePath (open arcs, spinner icons) must NOT have a forced close line.
                _sink.EndFigure(D2D1_FIGURE_END.Open);
                _figureOpen = false;
            }
            _sink.Close();
            ComHelper.Release(ref _sink);
        }
    }

    public void FillByWinding() => _sink!.SetFillMode(D2D1_FILL_MODE.Winding);

    public void MoveTo(float x, float y)
    {
        if (_figureOpen)
            _sink!.EndFigure(D2D1_FIGURE_END.Open);
        _sink!.BeginFigure(new D2D1_POINT_2F(x, y), D2D1_FIGURE_BEGIN.Filled);
        _figureOpen = true;
        _currentX = x;
        _currentY = y;
    }

    public void LineTo(float x, float y)
    {
        EnsureFigure();
        _sink!.AddLine(new D2D1_POINT_2F(x, y));
        _currentX = x;
        _currentY = y;
    }

    public void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle)
    {
        EnsureFigure();

        float cx = x + w / 2f;
        float cy = y + h / 2f;
        float rx = w / 2f;
        float ry = h / 2f;

        float startRad = startAngle * MathF.PI / 180f;
        float endRad = (startAngle + sweepAngle) * MathF.PI / 180f;

        float startX = cx + rx * MathF.Cos(startRad);
        float startY = cy + ry * MathF.Sin(startRad);
        float endX = cx + rx * MathF.Cos(endRad);
        float endY = cy + ry * MathF.Sin(endRad);

        if (!_figureOpen || (MathF.Abs(_currentX - startX) > 0.1f || MathF.Abs(_currentY - startY) > 0.1f))
        {
            _sink!.AddLine(new D2D1_POINT_2F(startX, startY));
        }

        var arcSegment = new D2D1_ARC_SEGMENT
        {
            Point = new D2D1_POINT_2F(endX, endY),
            Size = new D2D1_SIZE_F { Width = rx, Height = ry },
            RotationAngle = 0,
            SweepDirection = sweepAngle > 0 ? D2D1_SWEEP_DIRECTION.Clockwise : D2D1_SWEEP_DIRECTION.CounterClockwise,
            ArcSize = MathF.Abs(sweepAngle) > 180 ? D2D1_ARC_SIZE.Large : D2D1_ARC_SIZE.Small,
        };

        _sink!.AddArc(in arcSegment);
        _currentX = endX;
        _currentY = endY;
    }

    public void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y)
    {
        EnsureFigure();
        var segment = new D2D1_BEZIER_SEGMENT
        {
            Point1 = new D2D1_POINT_2F(cx1, cy1),
            Point2 = new D2D1_POINT_2F(cx2, cy2),
            Point3 = new D2D1_POINT_2F(x, y),
        };
        _sink!.AddBezier(in segment);
        _currentX = x;
        _currentY = y;
    }

    public void AddLine(float x1, float y1, float x2, float y2)
    {
        EnsureFigure();
        // Bridge to (x1, y1) if current point doesn't match, without starting a new figure
        if (MathF.Abs(_currentX - x1) > 0.01f || MathF.Abs(_currentY - y1) > 0.01f)
        {
            _sink!.AddLine(new D2D1_POINT_2F(x1, y1));
            _currentX = x1;
            _currentY = y1;
        }
        _sink!.AddLine(new D2D1_POINT_2F(x2, y2));
        _currentX = x2;
        _currentY = y2;
    }

    public void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle)
    {
        ArcTo(x, y, w, h, startAngle, sweepAngle);
    }

    public void AddEllipse(float x, float y, float w, float h)
    {
        float cx = x + w / 2f;
        float rx = w / 2f;
        float ry = h / 2f;

        MoveTo(cx + rx, y + ry);
        ArcTo(x, y, w, h, 0, 90);
        ArcTo(x, y, w, h, 90, 90);
        ArcTo(x, y, w, h, 180, 90);
        ArcTo(x, y, w, h, 270, 90);
        CloseFigure();
    }

    public void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2)
    {
        EnsureFigure();
        if (MathF.Abs(_currentX - x1) > 0.01f || MathF.Abs(_currentY - y1) > 0.01f)
        {
            _sink!.AddLine(new D2D1_POINT_2F(x1, y1));
            _currentX = x1;
            _currentY = y1;
        }
        BezierTo(cx1, cy1, cx2, cy2, x2, y2);
    }

    public void AddRoundedRect(float x, float y, float w, float h, float radius)
    {
        if (radius <= 0)
        {
            MoveTo(x, y);
            LineTo(x + w, y);
            LineTo(x + w, y + h);
            LineTo(x, y + h);
            CloseFigure();
            return;
        }

        // A radius past half the shorter side makes the straight segments negative and the
        // arcs fold back on themselves, drawing an inside-out shape.
        radius = Math.Min(radius, Math.Min(w, h) / 2f);

        float d = radius * 2;
        MoveTo(x + radius, y);
        LineTo(x + w - radius, y);
        ArcTo(x + w - d, y, d, d, 270, 90);
        LineTo(x + w, y + radius + (h - d));
        ArcTo(x + w - d, y + h - d, d, d, 0, 90);
        LineTo(x + radius, y + h);
        ArcTo(x, y + h - d, d, d, 90, 90);
        LineTo(x, y + radius);
        ArcTo(x, y, d, d, 180, 90);
        CloseFigure();
    }

    public void CloseFigure()
    {
        if (_figureOpen)
        {
            _sink!.EndFigure(D2D1_FIGURE_END.Closed);
            _figureOpen = false;
        }
    }

    public void StartFigure()
    {
        if (_figureOpen)
        {
            _sink!.EndFigure(D2D1_FIGURE_END.Open);
            _figureOpen = false;
        }
    }

    private void EnsureFigure()
    {
        if (!_figureOpen)
        {
            _sink!.BeginFigure(new D2D1_POINT_2F(_currentX, _currentY), D2D1_FIGURE_BEGIN.Filled);
            _figureOpen = true;
        }
    }

    public void Dispose()
    {
        Close();
        if (_geometry is not null)
        {
            ComHelper.Release(ref _geometry);
        }
    }
}
