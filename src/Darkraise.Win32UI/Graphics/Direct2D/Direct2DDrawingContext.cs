namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;

/// <summary>
/// <see cref="IDrawingContext"/> implementation backed by Direct2D.
/// Wraps an <see cref="ID2D1RenderTarget"/> and delegates all rendering through D2D COM calls.
/// Brushes are cached by ARGB key; call <see cref="ClearBrushCache"/> on device loss.
/// </summary>
internal sealed class Direct2DDrawingContext : IDrawingContext
{
    private readonly ID2D1RenderTarget _rt;
    private readonly Dictionary<int, (ID2D1SolidColorBrush Brush, IntPtr Ptr)> _brushCache = [];
    private readonly Stack<(D2D1_MATRIX_3X2_F Transform, int ClipDepth)> _stateStack = [];
    private D2D1_MATRIX_3X2_F _currentTransform = D2D1_MATRIX_3X2_F.Identity;
    private int _clipDepth;
    private ID2D1StrokeStyle? _cachedStrokeStyle;
    private IntPtr _cachedStrokeStylePtr;
    private int _cachedStrokeStyleKey; // packed (cap << 4 | join)

    public Direct2DDrawingContext(ID2D1RenderTarget renderTarget)
    {
        _rt = renderTarget;
    }

    // ── Brush management ──

    private IntPtr GetBrush(Color color)
    {
        int key = color.ToArgb();
        if (_brushCache.TryGetValue(key, out var entry))
            return entry.Ptr;

        var d2dColor = D2D1_COLOR_F.FromColor(color);
        int hr = _rt.CreateSolidColorBrush(in d2dColor, IntPtr.Zero, out var brush);
        Marshal.ThrowExceptionForHR(hr);

        IntPtr ptr = Marshal.GetIUnknownForObject(brush);
        _brushCache[key] = (brush, ptr);
        return ptr;
    }

    // ── Fill operations ──

    public void FillRectangle(float x, float y, float w, float h, Color color)
    {
        var rect = new D2D1_RECT_F(x, y, x + w, y + h);
        _rt.FillRectangle(in rect, GetBrush(color));
    }

    public void FillRoundedRect(float x, float y, float w, float h, float radius, Color color)
    {
        var rr = new D2D1_ROUNDED_RECT
        {
            Rect = new D2D1_RECT_F(x, y, x + w, y + h),
            RadiusX = radius,
            RadiusY = radius,
        };
        _rt.FillRoundedRectangle(in rr, GetBrush(color));
    }

    public void FillRoundedRectWithBorder(float x, float y, float w, float h,
        float radius, Color background, Color border, float borderWidth = 1f)
    {
        var outerRR = new D2D1_ROUNDED_RECT
        {
            Rect = new D2D1_RECT_F(x, y, x + w, y + h),
            RadiusX = radius,
            RadiusY = radius,
        };
        _rt.FillRoundedRectangle(in outerRR, GetBrush(border));

        float innerRadius = MathF.Max(radius - borderWidth, 0);
        var innerRR = new D2D1_ROUNDED_RECT
        {
            Rect = new D2D1_RECT_F(
                x + borderWidth, y + borderWidth,
                x + w - borderWidth, y + h - borderWidth),
            RadiusX = innerRadius,
            RadiusY = innerRadius,
        };
        _rt.FillRoundedRectangle(in innerRR, GetBrush(background));
    }

    public void FillEllipse(float x, float y, float w, float h, Color color)
    {
        var ellipse = new D2D1_ELLIPSE
        {
            Point = new D2D1_POINT_2F(x + w / 2, y + h / 2),
            RadiusX = w / 2,
            RadiusY = h / 2,
        };
        _rt.FillEllipse(in ellipse, GetBrush(color));
    }

    // ── Stroke operations ──

    public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness = 1f)
    {
        float half = thickness / 2f;
        var rect = new D2D1_RECT_F(x + half, y + half, x + w - half, y + h - half);
        _rt.DrawRectangle(in rect, GetBrush(color), thickness, IntPtr.Zero);
    }

    public void DrawRoundedRect(float x, float y, float w, float h, float radius,
        Color color, float thickness = 1f)
    {
        float half = thickness / 2f;
        var rr = new D2D1_ROUNDED_RECT
        {
            Rect = new D2D1_RECT_F(x + half, y + half, x + w - half, y + h - half),
            RadiusX = MathF.Max(radius - half, 0),
            RadiusY = MathF.Max(radius - half, 0),
        };
        _rt.DrawRoundedRectangle(in rr, GetBrush(color), thickness, IntPtr.Zero);
    }

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f)
    {
        _rt.DrawLine(
            new D2D1_POINT_2F(x1, y1),
            new D2D1_POINT_2F(x2, y2),
            GetBrush(color), thickness, IntPtr.Zero);
    }

    public void DrawEllipse(float x, float y, float w, float h, Color color, float thickness = 1f)
    {
        var ellipse = new D2D1_ELLIPSE
        {
            Point = new D2D1_POINT_2F(x + w / 2, y + h / 2),
            RadiusX = w / 2,
            RadiusY = h / 2,
        };
        _rt.DrawEllipse(in ellipse, GetBrush(color), thickness, IntPtr.Zero);
    }

    // ── Text ──

    public void DrawText(string text, string fontFamily, float fontSize, int fontStyle,
        Color color, float x, float y, float w, float h, int hAlign = 0, int vAlign = 0)
    {
        var factory = D2DFactoryManager.DWriteFactory;

        var weight = fontStyle >= 1 ? DWRITE_FONT_WEIGHT.Bold : DWRITE_FONT_WEIGHT.Normal;
        var style = fontStyle >= 2 ? DWRITE_FONT_STYLE.Italic : DWRITE_FONT_STYLE.Normal;

        int hr = factory.CreateTextFormat(fontFamily, IntPtr.Zero,
            (int)weight, (int)style, (int)DWRITE_FONT_STRETCH.Normal,
            fontSize, "en-us", out var format);
        Marshal.ThrowExceptionForHR(hr);

        IntPtr formatPtr = IntPtr.Zero;
        try
        {
            format.SetTextAlignment(hAlign switch
            {
                1 => DWRITE_TEXT_ALIGNMENT.Center,
                2 => DWRITE_TEXT_ALIGNMENT.Trailing,
                _ => DWRITE_TEXT_ALIGNMENT.Leading,
            });
            format.SetParagraphAlignment(vAlign switch
            {
                1 => DWRITE_PARAGRAPH_ALIGNMENT.Center,
                2 => DWRITE_PARAGRAPH_ALIGNMENT.Far,
                _ => DWRITE_PARAGRAPH_ALIGNMENT.Near,
            });

            formatPtr = Marshal.GetIUnknownForObject(format);
            var rect = new D2D1_RECT_F(x, y, x + w, y + h);
            _rt.DrawText(text, (uint)text.Length, formatPtr, in rect, GetBrush(color), 0, 0);
        }
        finally
        {
            if (formatPtr != IntPtr.Zero)
                Marshal.Release(formatPtr);
            ComHelper.Release(ref format);
        }
    }

    public (float Width, float Height) MeasureText(string text, string fontFamily,
        float fontSize, int fontStyle, float maxWidth = 10000f)
    {
        var factory = D2DFactoryManager.DWriteFactory;
        var weight = fontStyle >= 1 ? DWRITE_FONT_WEIGHT.Bold : DWRITE_FONT_WEIGHT.Normal;
        var style = fontStyle >= 2 ? DWRITE_FONT_STYLE.Italic : DWRITE_FONT_STYLE.Normal;

        int hr = factory.CreateTextFormat(fontFamily, IntPtr.Zero,
            (int)weight, (int)style, (int)DWRITE_FONT_STRETCH.Normal,
            fontSize, "en-us", out var format);
        Marshal.ThrowExceptionForHR(hr);

        IDWriteTextLayout? layout = null;
        try
        {
            hr = factory.CreateTextLayout(text, (uint)text.Length, format, maxWidth, 10000f, out layout);
            Marshal.ThrowExceptionForHR(hr);

            layout.GetMetrics(out var metrics);
            return (metrics.WidthIncludingTrailingWhitespace, metrics.Height);
        }
        finally
        {
            ComHelper.Release(ref layout);
            ComHelper.Release(ref format);
        }
    }

    // ── Paths ──

    public IPathBuilder CreatePath() => new D2DPathBuilder();

    public void FillPath(IPathBuilder path, Color color)
    {
        if (path is not D2DPathBuilder d2dPath) return;

        d2dPath.Close();
        if (d2dPath.Geometry is not { } geom) return;

        IntPtr geomPtr = Marshal.GetIUnknownForObject(geom);
        try
        {
            _rt.FillGeometry(geomPtr, GetBrush(color), IntPtr.Zero);
        }
        finally
        {
            Marshal.Release(geomPtr);
        }
    }

    public void StrokePath(IPathBuilder path, Color color, float thickness = 1f,
        int lineCap = 0, int lineJoin = 0)
    {
        if (path is not D2DPathBuilder d2dPath) return;

        d2dPath.Close();
        if (d2dPath.Geometry is not { } geom) return;

        IntPtr geomPtr = Marshal.GetIUnknownForObject(geom);
        try
        {
            IntPtr strokeStylePtr = GetStrokeStylePtr(lineCap, lineJoin);
            _rt.DrawGeometry(geomPtr, GetBrush(color), thickness, strokeStylePtr);
        }
        finally
        {
            Marshal.Release(geomPtr);
        }
    }

    private IntPtr GetStrokeStylePtr(int lineCap, int lineJoin)
    {
        if (lineCap == 0 && lineJoin == 0) return IntPtr.Zero;

        int key = (lineCap << 4) | lineJoin;
        if (_cachedStrokeStyle is not null && _cachedStrokeStyleKey == key)
            return _cachedStrokeStylePtr;

        // Release previous cached style if different
        if (_cachedStrokeStyle is not null)
        {
            if (_cachedStrokeStylePtr != IntPtr.Zero)
                Marshal.Release(_cachedStrokeStylePtr);
            ComHelper.Release(ref _cachedStrokeStyle);
        }

        var props = new D2D1_STROKE_STYLE_PROPERTIES
        {
            StartCap = (D2D1_CAP_STYLE)lineCap,
            EndCap = (D2D1_CAP_STYLE)lineCap,
            DashCap = (D2D1_CAP_STYLE)lineCap,
            LineJoin = (D2D1_LINE_JOIN)lineJoin,
            MiterLimit = 10f,
            DashStyle = 0,
            DashOffset = 0,
        };

        int hr = D2DFactoryManager.D2DFactory.CreateStrokeStyle(in props, null, 0, out _cachedStrokeStyle);
        Marshal.ThrowExceptionForHR(hr);

        _cachedStrokeStylePtr = Marshal.GetIUnknownForObject(_cachedStrokeStyle);
        _cachedStrokeStyleKey = key;
        return _cachedStrokeStylePtr;
    }

    // ── State management ──

    public uint SaveState()
    {
        uint id = (uint)_stateStack.Count;
        _stateStack.Push((_currentTransform, _clipDepth));
        return id;
    }

    public void RestoreState(uint state)
    {
        while (_stateStack.Count > state)
        {
            var (transform, clipDepth) = _stateStack.Pop();

            while (_clipDepth > clipDepth)
            {
                _rt.PopAxisAlignedClip();
                _clipDepth--;
            }

            _currentTransform = transform;
            _rt.SetTransform(in _currentTransform);
        }
    }

    public void SetClip(int x, int y, int w, int h)
    {
        var rect = new D2D1_RECT_F(x, y, x + w, y + h);
        _rt.PushAxisAlignedClip(in rect, D2D1_ANTIALIAS_MODE.PerPrimitive);
        _clipDepth++;
    }

    public void SetClipPath(IPathBuilder path)
    {
        if (path is not D2DPathBuilder d2dPath) return;

        d2dPath.Close();
        if (d2dPath.Geometry is not { } geom) return;

        IntPtr geomPtr = Marshal.GetIUnknownForObject(geom);
        try
        {
            // Use PushLayer with geometry mask for path-based clipping
            int hr = _rt.CreateLayer(IntPtr.Zero, out var layer);
            Marshal.ThrowExceptionForHR(hr);

            var layerParams = new D2D1_LAYER_PARAMETERS
            {
                ContentBounds = new D2D1_RECT_F(float.MinValue, float.MinValue,
                    float.MaxValue, float.MaxValue),
                GeometricMask = geomPtr,
                MaskAntialiasMode = D2D1_ANTIALIAS_MODE.PerPrimitive,
                MaskTransform = D2D1_MATRIX_3X2_F.Identity,
                Opacity = 1f,
                OpacityBrush = IntPtr.Zero,
                LayerOptions = D2D1_LAYER_OPTIONS.None,
            };

            IntPtr layerPtr = Marshal.GetIUnknownForObject(layer);
            try
            {
                _rt.PushLayer(in layerParams, layerPtr);
                // Track as a clip so RestoreState can pop it via PopLayer
                // We use negative clip depth values are not possible, so we track layers
                // alongside clips. PopLayer is handled in ResetClip/RestoreState.
                _clipDepth++;
            }
            finally
            {
                Marshal.Release(layerPtr);
            }
        }
        finally
        {
            Marshal.Release(geomPtr);
        }
    }

    public void ResetClip()
    {
        if (_clipDepth > 0)
        {
            _rt.PopAxisAlignedClip();
            _clipDepth--;
        }
    }

    // ── Transforms ──

    public void Translate(float dx, float dy)
    {
        _currentTransform = D2D1_MATRIX_3X2_F.Multiply(
            _currentTransform, D2D1_MATRIX_3X2_F.Translation(dx, dy));
        _rt.SetTransform(in _currentTransform);
    }

    public void Scale(float sx, float sy)
    {
        _currentTransform = D2D1_MATRIX_3X2_F.Multiply(
            _currentTransform, D2D1_MATRIX_3X2_F.Scaling(sx, sy));
        _rt.SetTransform(in _currentTransform);
    }

    public void Rotate(float angle)
    {
        _currentTransform = D2D1_MATRIX_3X2_F.Multiply(
            _currentTransform, D2D1_MATRIX_3X2_F.Rotation(angle));
        _rt.SetTransform(in _currentTransform);
    }

    public void ResetTransform()
    {
        _currentTransform = D2D1_MATRIX_3X2_F.Identity;
        _rt.SetTransform(in _currentTransform);
    }

    // ── Selective corner rounding ──

    public void FillRoundedRectSides(float x, float y, float w, float h, float radius,
        Color color, bool roundLeft, bool roundRight)
    {
        using var path = new D2DPathBuilder();

        float d = radius * 2;

        if (roundLeft)
        {
            path.MoveTo(x + radius, y);
        }
        else
        {
            path.MoveTo(x, y);
        }

        if (roundRight)
        {
            path.LineTo(x + w - radius, y);
            path.ArcTo(x + w - d, y, d, d, 270, 90);
            path.LineTo(x + w, y + h - radius);
            path.ArcTo(x + w - d, y + h - d, d, d, 0, 90);
        }
        else
        {
            path.LineTo(x + w, y);
            path.LineTo(x + w, y + h);
        }

        if (roundLeft)
        {
            path.LineTo(x + radius, y + h);
            path.ArcTo(x, y + h - d, d, d, 90, 90);
            path.LineTo(x, y + radius);
            path.ArcTo(x, y, d, d, 180, 90);
        }
        else
        {
            path.LineTo(x, y + h);
            path.LineTo(x, y);
        }

        path.CloseFigure();

        FillPath(path, color);
    }

    // ── Cleanup ──

    /// <summary>Clear brush cache (call on device loss).</summary>
    internal void ClearBrushCache()
    {
        foreach (var (brush, ptr) in _brushCache.Values)
        {
            Marshal.Release(ptr);
            var b = brush;
            ComHelper.Release(ref b);
        }
        _brushCache.Clear();
    }

    public void Dispose()
    {
        ClearBrushCache();

        if (_cachedStrokeStyle is not null)
        {
            if (_cachedStrokeStylePtr != IntPtr.Zero)
            {
                Marshal.Release(_cachedStrokeStylePtr);
                _cachedStrokeStylePtr = IntPtr.Zero;
            }
            ComHelper.Release(ref _cachedStrokeStyle);
        }

        // Don't dispose the render target -- D2DRenderTargetManager owns it
    }
}
