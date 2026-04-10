namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;

/// <summary>
/// <see cref="IDrawingContext"/> implementation backed by Direct2D.
/// Wraps an <see cref="ID2D1RenderTarget"/> and delegates all rendering through D2D COM calls.
/// Brushes are cached by ARGB key; call <see cref="ClearBrushCache"/> on device loss.
/// </summary>
internal sealed class Direct2DDrawingContext : IDrawingContext
{
    private enum ClipKind { AxisAligned, GeometryLayer, OpacityLayer }

    private readonly ID2D1RenderTarget _rt;
    private readonly D2DDeviceContextHelper? _deviceContext;
    private Dictionary<int, ID2D1SolidColorBrush> _brushCache = [];
    private Dictionary<int, ID2D1SolidColorBrush> _brushCachePrev = [];
    private readonly Dictionary<(string Family, float Size, int Style, int HAlign, int VAlign, bool Wrap), IDWriteTextFormat> _textFormatCache = [];
    private readonly Stack<(D2D1_MATRIX_3X2_F Transform, int ClipDepth)> _stateStack = [];
    private readonly Stack<(ClipKind Kind, IntPtr GeomPtr)> _clipStack = [];
    private D2D1_MATRIX_3X2_F _currentTransform = D2D1_MATRIX_3X2_F.Identity;
    private readonly Dictionary<int, ID2D1StrokeStyle> _strokeStyleCache = [];

    public Direct2DDrawingContext(ID2D1RenderTarget renderTarget,
        D2DDeviceContextHelper? deviceContext = null)
    {
        _rt = renderTarget;
        _deviceContext = deviceContext;
    }

    /// <summary>
    /// Reset per-frame state while preserving cached resources (brushes, formats, styles).
    /// Called at the start of each paint after BeginDraw — the render target's internal
    /// clip/layer state is already clean from BeginDraw, so just clear our tracking stacks.
    /// </summary>
    internal void BeginFrame()
    {
        // Release any held geometry pointers from the previous frame
        foreach (var (_, geomPtr) in _clipStack)
        {
            if (geomPtr != IntPtr.Zero) Marshal.Release(geomPtr);
        }
        _clipStack.Clear();
        _stateStack.Clear();
        _currentTransform = D2D1_MATRIX_3X2_F.Identity;
        _rt.SetTransform(in _currentTransform);

        // Generational brush eviction: release brushes not used since the
        // previous frame, then rotate current → previous. Stable theme
        // colors are promoted each frame and never recreated. Transient
        // transition-interpolated colors are evicted 1-2 frames after use.
        foreach (var brush in _brushCachePrev.Values)
        {
            var b = brush;
            ComHelper.Release(ref b);
        }
        _brushCachePrev.Clear();
        (_brushCache, _brushCachePrev) = (_brushCachePrev, _brushCache);

        // Grayscale AA works correctly inside opacity layers (PushLayer);
        // ClearType requires opaque background knowledge and breaks in composited layers.
        _rt.SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.Grayscale);
    }

    // ── Brush management ──

    private ID2D1SolidColorBrush GetBrush(Color color)
    {
        int key = color.ToArgb();
        if (_brushCache.TryGetValue(key, out var brush))
            return brush;

        if (_brushCachePrev.Remove(key, out brush))
        {
            _brushCache[key] = brush;
            return brush;
        }

        var d2dColor = D2D1_COLOR_F.FromColor(color);
        int hr = _rt.CreateSolidColorBrush(in d2dColor, IntPtr.Zero, out brush);
        Marshal.ThrowExceptionForHR(hr);

        _brushCache[key] = brush;
        return brush;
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
        _rt.DrawRectangle(in rect, GetBrush(color), thickness, null);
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
        _rt.DrawRoundedRectangle(in rr, GetBrush(color), thickness, null);
    }

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f)
    {
        _rt.DrawLine(
            new D2D1_POINT_2F(x1, y1),
            new D2D1_POINT_2F(x2, y2),
            GetBrush(color), thickness, null);
    }

    public void DrawEllipse(float x, float y, float w, float h, Color color, float thickness = 1f)
    {
        var ellipse = new D2D1_ELLIPSE
        {
            Point = new D2D1_POINT_2F(x + w / 2, y + h / 2),
            RadiusX = w / 2,
            RadiusY = h / 2,
        };
        _rt.DrawEllipse(in ellipse, GetBrush(color), thickness, null);
    }

    // ── Text ──

    // UI text is single-line by default: tab headers, button captions, list rows etc. all want
    // clip-on-overflow, not DirectWrite's default word wrap. Label (and anything else that needs
    // multi-line layout) opts in via wordWrap = true, which produces a distinct cached format.
    private IDWriteTextFormat GetTextFormat(string fontFamily, float fontSize, int fontStyle,
        int hAlign = 0, int vAlign = 0, bool wordWrap = false)
    {
        var key = (fontFamily, fontSize, fontStyle, hAlign, vAlign, wordWrap);
        if (_textFormatCache.TryGetValue(key, out var cached))
            return cached;

        var weight = (fontStyle & 1) != 0 ? DWRITE_FONT_WEIGHT.Bold : DWRITE_FONT_WEIGHT.Normal;
        var style = (fontStyle & 2) != 0 ? DWRITE_FONT_STYLE.Italic : DWRITE_FONT_STYLE.Normal;

        int hr = D2DFactoryManager.DWriteFactory.CreateTextFormat(fontFamily, IntPtr.Zero,
            (int)weight, (int)style, (int)DWRITE_FONT_STRETCH.Normal,
            fontSize, "en-us", out var format);
        Marshal.ThrowExceptionForHR(hr);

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
        format.SetWordWrapping(wordWrap ? DWRITE_WORD_WRAPPING.Wrap : DWRITE_WORD_WRAPPING.NoWrap);

        _textFormatCache[key] = format;
        return format;
    }

    public void DrawText(string text, string fontFamily, float fontSize, int fontStyle,
        Color color, float x, float y, float w, float h, int hAlign = 0, int vAlign = 0,
        bool wordWrap = false)
    {
        var format = GetTextFormat(fontFamily, fontSize, fontStyle, hAlign, vAlign, wordWrap);
        var rect = new D2D1_RECT_F(x, y, x + w, y + h);
        _rt.DrawText(text, (uint)text.Length, format, in rect, GetBrush(color),
            2, 0); // D2D1_DRAW_TEXT_OPTIONS_CLIP = 2 — prevent text overflow
    }

    public (float Width, float Height) MeasureText(string text, string fontFamily,
        float fontSize, int fontStyle, float maxWidth = 10000f, bool wordWrap = false)
    {
        var format = GetTextFormat(fontFamily, fontSize, fontStyle, wordWrap: wordWrap);

        int hr = D2DFactoryManager.DWriteFactory.CreateTextLayout(
            text, (uint)text.Length, format, maxWidth, 10000f, out var layout);
        Marshal.ThrowExceptionForHR(hr);

        try
        {
            layout.GetMetrics(out var metrics);
            return (metrics.WidthIncludingTrailingWhitespace, metrics.Height);
        }
        finally
        {
            ComHelper.Release(ref layout);
        }
    }

    // ── Paths ──

    public IPathBuilder CreatePath() => new D2DPathBuilder();

    public void FillPath(IPathBuilder path, Color color)
    {
        if (path is not D2DPathBuilder d2dPath) return;

        if (!d2dPath.IsClosed) d2dPath.Close();
        if (d2dPath.Geometry is not { } geom) return;

        _rt.FillGeometry(geom, GetBrush(color), null);
    }

    public void StrokePath(IPathBuilder path, Color color, float thickness = 1f,
        int lineCap = 0, int lineJoin = 0)
    {
        if (path is not D2DPathBuilder d2dPath) return;

        if (!d2dPath.IsClosed) d2dPath.Close();
        if (d2dPath.Geometry is not { } geom) return;

        var strokeStyle = GetStrokeStyle(lineCap, lineJoin);
        _rt.DrawGeometry(geom, GetBrush(color), thickness, strokeStyle);
    }

    private ID2D1StrokeStyle? GetStrokeStyle(int lineCap, int lineJoin)
    {
        if (lineCap == 0 && lineJoin == 0) return null;

        int key = (lineCap << 8) | lineJoin;
        if (_strokeStyleCache.TryGetValue(key, out var cached))
            return cached;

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

        int hr = D2DFactoryManager.D2DFactory.CreateStrokeStyle(in props, null, 0, out var style);
        Marshal.ThrowExceptionForHR(hr);

        _strokeStyleCache[key] = style;
        return style;
    }

    // ── State management ──

    public uint SaveState()
    {
        uint id = (uint)_stateStack.Count;
        _stateStack.Push((_currentTransform, _clipStack.Count));
        return id;
    }

    public void RestoreState(uint state)
    {
        while (_stateStack.Count > state)
        {
            var (transform, clipDepth) = _stateStack.Pop();

            while (_clipStack.Count > clipDepth)
                ResetClip();

            _currentTransform = transform;
            _rt.SetTransform(in _currentTransform);
        }
    }

    public void SetClip(int x, int y, int w, int h)
    {
        var rect = new D2D1_RECT_F(x, y, x + w, y + h);
        _rt.PushAxisAlignedClip(in rect, D2D1_ANTIALIAS_MODE.PerPrimitive);
        _clipStack.Push((ClipKind.AxisAligned, IntPtr.Zero));
    }

    public void SetClipPath(IPathBuilder path)
    {
        if (path is not D2DPathBuilder d2dPath) return;

        if (!d2dPath.IsClosed) d2dPath.Close();
        if (d2dPath.Geometry is not { } geom) return;

        // PushLayer with GeometricMask is broken with [GeneratedComInterface] —
        // the D2D1_LAYER_PARAMETERS struct marshaling corrupts the geometry pointer.
        // Fall back to the geometry's axis-aligned bounding box.
        int hr = geom.GetBounds(IntPtr.Zero, out var bounds);
        Marshal.ThrowExceptionForHR(hr);
        _rt.PushAxisAlignedClip(in bounds, D2D1_ANTIALIAS_MODE.PerPrimitive);
        _clipStack.Push((ClipKind.AxisAligned, IntPtr.Zero));
    }

    public void ResetClip()
    {
        if (_clipStack.Count == 0) return;
        var (kind, geomPtr) = _clipStack.Pop();
        switch (kind)
        {
            case ClipKind.AxisAligned:
                _rt.PopAxisAlignedClip();
                break;
            case ClipKind.GeometryLayer:
                _rt.PopLayer();
                if (geomPtr != IntPtr.Zero) Marshal.Release(geomPtr);
                break;
            case ClipKind.OpacityLayer:
                _rt.PopLayer();
                break;
        }
    }

    // ── Opacity layers ──

    public void PushOpacity(float opacity)
    {
        var layerParams = new D2D1_LAYER_PARAMETERS
        {
            ContentBounds = new D2D1_RECT_F(float.NegativeInfinity, float.NegativeInfinity,
                float.PositiveInfinity, float.PositiveInfinity),
            GeometricMask = IntPtr.Zero,
            MaskAntialiasMode = D2D1_ANTIALIAS_MODE.PerPrimitive,
            MaskTransform = D2D1_MATRIX_3X2_F.Identity,
            Opacity = opacity,
            OpacityBrush = IntPtr.Zero,
            LayerOptions = D2D1_LAYER_OPTIONS.None,
        };

        _rt.PushLayer(in layerParams, null);
        _clipStack.Push((ClipKind.OpacityLayer, IntPtr.Zero));
    }

    public void PopOpacity()
    {
        if (_clipStack.Count > 0 && _clipStack.Peek().Kind == ClipKind.OpacityLayer)
        {
            _clipStack.Pop();
            _rt.PopLayer();
        }
    }

    // ── Box shadow ──
    //
    // Upgrade path when _deviceContext.IsAvailable (ID2D1DeviceContext obtained via QI):
    //
    //   1. CreateCompatibleRenderTarget on the device context to get an off-screen bitmap RT.
    //   2. Draw the shadow shape (spread-expanded rounded rect, solid color) into that bitmap RT.
    //   3. CreateEffect(CLSID_D2D1GaussianBlur) on the device context.
    //   4. Set D2D1_GAUSSIANBLUR_PROP_STANDARD_DEVIATION = blurRadius / 3 (D2D stddev maps to ~3x CSS blur).
    //   5. Set D2D1_GAUSSIANBLUR_PROP_BORDER_MODE = D2D1_BORDER_MODE_SOFT.
    //   6. Wire the bitmap as the effect input (ID2D1Effect::SetInput).
    //   7. DrawImage on the device context at (ox, oy) offset to composite the blurred shadow
    //      beneath the control content.
    //
    //   Raw vtable offsets on ID2D1DeviceContext (slot 0 = first method after ID2D1RenderTarget's 53):
    //     CreateEffect  → slot 6  (vtable index 53 + 6  = 59, i.e. byte offset 59 * sizeof(IntPtr))
    //     DrawImage     → slot 26 (vtable index 53 + 26 = 79, i.e. byte offset 79 * sizeof(IntPtr))
    //
    //   Both calls require unsafe vtable dispatch via Marshal.GetDelegateForFunctionPointer.
    //   This is deferred to a follow-up once the QI path is verified to produce a valid dcPtr.
    //
    // Current implementation: 5-layer rounded-rect alpha approximation (works on all Windows versions).

    public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow)
    {
        if (shadow.IsNone || shadow.Inset) return;

        // TODO: when _deviceContext?.IsAvailable == true, use GaussianBlur effect path above.

        const int layers = 5;
        float blur = shadow.BlurRadius;
        float spread = shadow.SpreadRadius;
        float ox = shadow.OffsetX;
        float oy = shadow.OffsetY;
        byte baseAlpha = shadow.Color.A;

        for (int i = layers; i >= 1; i--)
        {
            float expand = spread + blur * i / layers;
            byte alpha = (byte)(baseAlpha * i / (layers * 2));
            var color = new Color(shadow.Color.R, shadow.Color.G, shadow.Color.B, alpha);
            FillRoundedRect(x + ox - expand, y + oy - expand,
                w + expand * 2, h + expand * 2, radius + expand, color);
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

    public void FillRoundedRectTopBottom(float x, float y, float w, float h, float radius,
        Color color, bool roundTop, bool roundBottom)
    {
        if (roundTop && roundBottom)
        {
            FillRoundedRect(x, y, w, h, radius, color);
            return;
        }

        if (!roundTop && !roundBottom)
        {
            FillRectangle(x, y, w, h, color);
            return;
        }

        using var path = new D2DPathBuilder();
        float d = radius * 2;

        if (roundTop)
        {
            path.MoveTo(x, y + radius);
            path.ArcTo(x, y, d, d, 180, 90);
            path.LineTo(x + w - radius, y);
            path.ArcTo(x + w - d, y, d, d, 270, 90);
            path.LineTo(x + w, y + h);
            path.LineTo(x, y + h);
        }
        else
        {
            path.MoveTo(x, y);
            path.LineTo(x + w, y);
            path.LineTo(x + w, y + h - radius);
            path.ArcTo(x + w - d, y + h - d, d, d, 0, 90);
            path.LineTo(x + radius, y + h);
            path.ArcTo(x, y + h - d, d, d, 90, 90);
        }

        path.CloseFigure();
        FillPath(path, color);
    }

    // ── Cleanup ──

    /// <summary>Clear cached GPU resources (call on device loss).</summary>
    internal void ClearBrushCache()
    {
        foreach (var brush in _brushCache.Values)
        {
            var b = brush;
            ComHelper.Release(ref b);
        }
        _brushCache.Clear();

        foreach (var brush in _brushCachePrev.Values)
        {
            var b = brush;
            ComHelper.Release(ref b);
        }
        _brushCachePrev.Clear();

        foreach (var format in _textFormatCache.Values)
        {
            var f = format;
            ComHelper.Release(ref f);
        }
        _textFormatCache.Clear();
    }

    public void Dispose()
    {
        ClearBrushCache();

        foreach (var style in _strokeStyleCache.Values)
        {
            var s = style;
            ComHelper.Release(ref s);
        }
        _strokeStyleCache.Clear();

        // Release any held geometry pointers
        foreach (var (_, geomPtr) in _clipStack)
        {
            if (geomPtr != IntPtr.Zero) Marshal.Release(geomPtr);
        }
        _clipStack.Clear();

        // Don't dispose the render target -- D2DRenderTargetManager owns it
    }
}
