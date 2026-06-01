namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

/// <summary>
/// <see cref="IDrawingContext"/> implementation backed by Direct2D.
/// Wraps an <see cref="ID2D1RenderTarget"/> and delegates all rendering through D2D COM calls.
/// Brushes are cached by ARGB key; call <see cref="ClearBrushCache"/> on device loss.
/// </summary>
internal sealed class Direct2DDrawingContext : IDrawingContext
{
    private enum ClipKind
    {
        AxisAligned,
        GeometryLayer,
        OpacityLayer,
    }

    private readonly ID2D1RenderTarget _rt;
    private readonly D2DDeviceContextHelper? _deviceContext;
    private Dictionary<int, ID2D1SolidColorBrush> _brushCache = [];
    private Dictionary<int, ID2D1SolidColorBrush> _brushCachePrev = [];
    private readonly Dictionary<
        (string Family, float Size, int Style, int HAlign, int VAlign, bool Wrap),
        IDWriteTextFormat
    > _textFormatCache = [];

    // Measure results cached by (text, format key). Eliminates the per-call
    // IDWriteTextLayout COM allocation that previously dominated hit-test loops.
    // Bounded to keep the cache from growing without limit when text content
    // varies widely (e.g. log views, table cells).
    private const int MaxMeasureCacheEntries = 256;
    private readonly Dictionary<
        (string Text, string Family, float Size, int Style, float MaxWidth, bool Wrap),
        (float W, float H)
    > _measureCache = [];
    private readonly Stack<(D2D1_MATRIX_3X2_F Transform, int ClipDepth)> _stateStack = [];
    private readonly Stack<(ClipKind Kind, IntPtr GeomPtr)> _clipStack = [];
    private D2D1_MATRIX_3X2_F _currentTransform = D2D1_MATRIX_3X2_F.Identity;
    private readonly Dictionary<int, ID2D1StrokeStyle> _strokeStyleCache = [];

    public Direct2DDrawingContext(ID2D1RenderTarget renderTarget, D2DDeviceContextHelper? deviceContext = null)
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
            if (geomPtr != IntPtr.Zero)
                Marshal.Release(geomPtr);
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
        if (color.A == 0)
            return;
        var rect = new D2D1_RECT_F(x, y, x + w, y + h);
        _rt.FillRectangle(in rect, GetBrush(color));
    }

    // Clamp a uniform corner radius to half the shorter side. D2D's
    // RoundedRectangle clamps RadiusX and RadiusY INDEPENDENTLY (to w/2 and h/2),
    // so an oversized radius (e.g. the 9999 "pill" value on a wide-but-short
    // button) becomes an ellipse rather than a capsule. Clamping here keeps
    // RadiusX == RadiusY so the corners stay circular — a true pill.
    private static float ClampRadius(float radius, float w, float h) =>
        MathF.Min(radius, MathF.Min(MathF.Abs(w), MathF.Abs(h)) * 0.5f);

    public void FillRoundedRect(float x, float y, float w, float h, float radius, Color color)
    {
        if (color.A == 0)
            return;
        float r = ClampRadius(radius, w, h);
        var rr = new D2D1_ROUNDED_RECT
        {
            Rect = new D2D1_RECT_F(x, y, x + w, y + h),
            RadiusX = r,
            RadiusY = r,
        };
        _rt.FillRoundedRectangle(in rr, GetBrush(color));
    }

    public void FillRoundedRectWithBorder(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color background,
        Color border,
        float borderWidth = 1f
    )
    {
        // No border requested: collapse to a plain fill so we never paint the
        // whole rectangle in the border color.
        if (borderWidth <= 0f)
        {
            FillRoundedRect(x, y, w, h, radius, background);
            return;
        }

        float outerR = ClampRadius(radius, w, h);
        var outerRR = new D2D1_ROUNDED_RECT
        {
            Rect = new D2D1_RECT_F(x, y, x + w, y + h),
            RadiusX = outerR,
            RadiusY = outerR,
        };
        _rt.FillRoundedRectangle(in outerRR, GetBrush(border));

        float innerRadius = MathF.Max(ClampRadius(radius, w, h) - borderWidth, 0);
        var innerRR = new D2D1_ROUNDED_RECT
        {
            Rect = new D2D1_RECT_F(x + borderWidth, y + borderWidth, x + w - borderWidth, y + h - borderWidth),
            RadiusX = innerRadius,
            RadiusY = innerRadius,
        };
        _rt.FillRoundedRectangle(in innerRR, GetBrush(background));
    }

    public void FillEllipse(float x, float y, float w, float h, Color color)
    {
        if (color.A == 0)
            return;
        var ellipse = new D2D1_ELLIPSE
        {
            Point = new D2D1_POINT_2F(x + w / 2, y + h / 2),
            RadiusX = w / 2,
            RadiusY = h / 2,
        };
        _rt.FillEllipse(in ellipse, GetBrush(color));
    }

    public unsafe void FillRoundedRectGradient(float x, float y, float w, float h, CornerRadius radius, LinearGradient gradient)
    {
        var stops = gradient.Stops.Span;
        if (stops.Length == 0)
            return;
        if (stops.Length == 1)
        {
            FillRoundedRect(x, y, w, h, radius.TopLeft, stops[0].Color);
            return;
        }

        // Build the native gradient-stop array, paying for the COM call only
        // once per fill. The marshalled D2D1_GRADIENT_STOP struct is blittable
        // so a pinned array is enough — no copying through the COM marshaller.
        var nativeStops = new D2D1_GRADIENT_STOP[stops.Length];
        for (int i = 0; i < stops.Length; i++)
        {
            nativeStops[i].Position = stops[i].Position;
            nativeStops[i].Color = D2D1_COLOR_F.FromColor(stops[i].Color);
        }

        var pin = System.Runtime.InteropServices.GCHandle.Alloc(nativeStops, System.Runtime.InteropServices.GCHandleType.Pinned);
        IntPtr stopsCol = IntPtr.Zero;
        IntPtr brushPtr = IntPtr.Zero;
        IntPtr rtPtr = IntPtr.Zero;
        try
        {
            int hr = _rt.CreateGradientStopCollection(pin.AddrOfPinnedObject(), (uint)nativeStops.Length, 0, 0, out stopsCol);
            if (hr != 0)
            {
                FillFallback(x, y, w, h, radius, gradient);
                return;
            }

            var brushProps = new D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES
            {
                StartPoint = new D2D1_POINT_2F(x + gradient.Start.X * w, y + gradient.Start.Y * h),
                EndPoint = new D2D1_POINT_2F(x + gradient.End.X * w, y + gradient.End.Y * h),
            };
            hr = _rt.CreateLinearGradientBrush((IntPtr)(&brushProps), IntPtr.Zero, stopsCol, out brushPtr);
            if (hr != 0 || brushPtr == IntPtr.Zero)
            {
                FillFallback(x, y, w, h, radius, gradient);
                return;
            }

            // FillRoundedRectangle is the 16th method of ID2D1RenderTarget;
            // vtable index = 3 (IUnknown) + 1 (Resource.GetFactory) + 16 - 1 = 19.
            rtPtr = (IntPtr)ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged(_rt);
            if (rtPtr == IntPtr.Zero)
            {
                FillFallback(x, y, w, h, radius, gradient);
                return;
            }

            float gr = ClampRadius(radius.TopLeft, w, h);
            var rr = new D2D1_ROUNDED_RECT
            {
                Rect = new D2D1_RECT_F(x, y, x + w, y + h),
                RadiusX = gr,
                RadiusY = gr,
            };
            IntPtr* vtbl = *(IntPtr**)rtPtr;
            var fillRR = (delegate* unmanaged[Stdcall]<IntPtr, D2D1_ROUNDED_RECT*, IntPtr, void>)vtbl[19];
            fillRR(rtPtr, &rr, brushPtr);
        }
        catch
        {
            // Any unexpected COM/marshal failure: fall back to the stripe paint
            // path so consumers still see a gradient, just less smooth.
            FillFallback(x, y, w, h, radius, gradient);
        }
        finally
        {
            if (brushPtr != IntPtr.Zero)
                System.Runtime.InteropServices.Marshal.Release(brushPtr);
            if (stopsCol != IntPtr.Zero)
                System.Runtime.InteropServices.Marshal.Release(stopsCol);
            if (rtPtr != IntPtr.Zero)
                ComInterfaceMarshaller<ID2D1RenderTarget>.Free((void*)rtPtr);
            pin.Free();
        }
    }

    private void FillFallback(float x, float y, float w, float h, CornerRadius radius, LinearGradient gradient)
    {
        // Inline the stripe interpolation so we don't call into the default
        // interface method (which would recurse back here).
        var stops = gradient.Stops.Span;
        const int stripes = 32;
        float stripeH = h / stripes;
        for (int i = 0; i < stripes; i++)
        {
            float t = (i + 0.5f) / stripes;
            Color color;
            if (t <= stops[0].Position)
                color = stops[0].Color;
            else if (t >= stops[^1].Position)
                color = stops[^1].Color;
            else
            {
                color = stops[^1].Color;
                for (int j = 1; j < stops.Length; j++)
                {
                    if (t <= stops[j].Position)
                    {
                        float span = stops[j].Position - stops[j - 1].Position;
                        float local = span <= 0 ? 0 : (t - stops[j - 1].Position) / span;
                        color = Color.Lerp(stops[j - 1].Color, stops[j].Color, local);
                        break;
                    }
                }
            }
            float sy = y + i * stripeH;
            if (i == 0 || i == stripes - 1)
                FillRoundedRect(x, sy, w, stripeH + 1, radius.TopLeft, color);
            else
                FillRectangle(x, sy, w, stripeH + 1, color);
        }
    }

    // ── Stroke operations ──

    public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness = 1f)
    {
        if (color.A == 0 || thickness <= 0f)
            return;
        float half = thickness / 2f;
        var rect = new D2D1_RECT_F(x + half, y + half, x + w - half, y + h - half);
        _rt.DrawRectangle(in rect, GetBrush(color), thickness, null);
    }

    public void DrawRoundedRect(float x, float y, float w, float h, float radius, Color color, float thickness = 1f)
    {
        if (color.A == 0 || thickness <= 0f)
            return;
        float half = thickness / 2f;
        float r = MathF.Max(ClampRadius(radius, w, h) - half, 0);
        var rr = new D2D1_ROUNDED_RECT
        {
            Rect = new D2D1_RECT_F(x + half, y + half, x + w - half, y + h - half),
            RadiusX = r,
            RadiusY = r,
        };
        _rt.DrawRoundedRectangle(in rr, GetBrush(color), thickness, null);
    }

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f)
    {
        if (color.A == 0 || thickness <= 0f)
            return;
        _rt.DrawLine(new D2D1_POINT_2F(x1, y1), new D2D1_POINT_2F(x2, y2), GetBrush(color), thickness, null);
    }

    public void DrawEllipse(float x, float y, float w, float h, Color color, float thickness = 1f)
    {
        if (color.A == 0 || thickness <= 0f)
            return;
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
    private IDWriteTextFormat GetTextFormat(
        string fontFamily,
        float fontSize,
        int fontStyle,
        int hAlign = 0,
        int vAlign = 0,
        bool wordWrap = false
    )
    {
        var key = (fontFamily, fontSize, fontStyle, hAlign, vAlign, wordWrap);
        if (_textFormatCache.TryGetValue(key, out var cached))
            return cached;

        var weight = (fontStyle & 1) != 0 ? DWRITE_FONT_WEIGHT.Bold : DWRITE_FONT_WEIGHT.Normal;
        var style = (fontStyle & 2) != 0 ? DWRITE_FONT_STYLE.Italic : DWRITE_FONT_STYLE.Normal;

        int hr = D2DFactoryManager.DWriteFactory.CreateTextFormat(
            fontFamily,
            IntPtr.Zero,
            (int)weight,
            (int)style,
            (int)DWRITE_FONT_STRETCH.Normal,
            fontSize,
            "en-us",
            out var format
        );
        Marshal.ThrowExceptionForHR(hr);

        format.SetTextAlignment(
            hAlign switch
            {
                1 => DWRITE_TEXT_ALIGNMENT.Center,
                2 => DWRITE_TEXT_ALIGNMENT.Trailing,
                _ => DWRITE_TEXT_ALIGNMENT.Leading,
            }
        );
        format.SetParagraphAlignment(
            vAlign switch
            {
                1 => DWRITE_PARAGRAPH_ALIGNMENT.Center,
                2 => DWRITE_PARAGRAPH_ALIGNMENT.Far,
                _ => DWRITE_PARAGRAPH_ALIGNMENT.Near,
            }
        );
        format.SetWordWrapping(wordWrap ? DWRITE_WORD_WRAPPING.Wrap : DWRITE_WORD_WRAPPING.NoWrap);

        _textFormatCache[key] = format;
        return format;
    }

    public void DrawText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        Color color,
        float x,
        float y,
        float w,
        float h,
        int hAlign = 0,
        int vAlign = 0,
        bool wordWrap = false
    )
    {
        var format = GetTextFormat(fontFamily, fontSize, fontStyle, hAlign, vAlign, wordWrap);
        var rect = new D2D1_RECT_F(x, y, x + w, y + h);
        _rt.DrawText(text, (uint)text.Length, format, in rect, GetBrush(color), 2, 0); // D2D1_DRAW_TEXT_OPTIONS_CLIP = 2 — prevent text overflow
    }

    public (float Width, float Height) MeasureText(
        string text,
        string fontFamily,
        float fontSize,
        int fontStyle,
        float maxWidth = 10000f,
        bool wordWrap = false
    )
    {
        var key = (text, fontFamily, fontSize, fontStyle, maxWidth, wordWrap);
        if (_measureCache.TryGetValue(key, out var cached))
            return cached;

        var format = GetTextFormat(fontFamily, fontSize, fontStyle, wordWrap: wordWrap);

        int hr = D2DFactoryManager.DWriteFactory.CreateTextLayout(
            text,
            (uint)text.Length,
            format,
            maxWidth,
            10000f,
            out var layout
        );
        Marshal.ThrowExceptionForHR(hr);

        (float W, float H) result;
        try
        {
            layout.GetMetrics(out var metrics);
            result = (metrics.WidthIncludingTrailingWhitespace, metrics.Height);
        }
        finally
        {
            ComHelper.Release(ref layout);
        }

        // Cap cache size — drop the oldest half when full. Insertion order in
        // Dictionary<K,V> is preserved, so iterating Keys yields oldest-first.
        if (_measureCache.Count >= MaxMeasureCacheEntries)
        {
            int dropCount = MaxMeasureCacheEntries / 2;
            int dropped = 0;
            var toRemove = new List<(string, string, float, int, float, bool)>(dropCount);
            foreach (var k in _measureCache.Keys)
            {
                toRemove.Add(k);
                if (++dropped >= dropCount)
                    break;
            }
            foreach (var k in toRemove)
                _measureCache.Remove(k);
        }
        _measureCache[key] = result;
        return result;
    }

    // ── Paths ──

    public IPathBuilder CreatePath() => new D2DPathBuilder();

    public void FillPath(IPathBuilder path, Color color)
    {
        if (path is not D2DPathBuilder d2dPath)
            return;

        if (!d2dPath.IsClosed)
            d2dPath.Close();
        if (d2dPath.Geometry is not { } geom)
            return;

        _rt.FillGeometry(geom, GetBrush(color), null);
    }

    public void StrokePath(IPathBuilder path, Color color, float thickness = 1f, int lineCap = 0, int lineJoin = 0)
    {
        if (path is not D2DPathBuilder d2dPath)
            return;

        if (!d2dPath.IsClosed)
            d2dPath.Close();
        if (d2dPath.Geometry is not { } geom)
            return;

        var strokeStyle = GetStrokeStyle(lineCap, lineJoin);
        _rt.DrawGeometry(geom, GetBrush(color), thickness, strokeStyle);
    }

    private ID2D1StrokeStyle? GetStrokeStyle(int lineCap, int lineJoin)
    {
        if (lineCap == 0 && lineJoin == 0)
            return null;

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

    public void SetClipRoundedRect(float x, float y, float w, float h, CornerRadius radius)
    {
        // No rounding requested — fast path through axis-aligned clip.
        if (!radius.HasRounding)
        {
            SetClip((int)x, (int)y, (int)w, (int)h);
            return;
        }

        // Build the rounded-rect geometry. The factory hands back a raw IntPtr,
        // so we never have to round-trip the geometry pointer through a
        // [GeneratedComInterface] struct field (which is the marshaling path
        // that previously corrupted PushLayer's GeometricMask).
        IntPtr geomPtr;
        if (radius.IsUniform)
        {
            float r = ClampRadius(radius.TopLeft, w, h);
            var rr = new D2D1_ROUNDED_RECT
            {
                Rect = new D2D1_RECT_F(x, y, x + w, y + h),
                RadiusX = r,
                RadiusY = r,
            };
            int hr = D2DFactoryManager.D2DFactory.CreateRoundedRectangleGeometry(in rr, out geomPtr);
            Marshal.ThrowExceptionForHR(hr);
        }
        else
        {
            // Asymmetric corners require a path geometry. Fall back to the
            // bounding box for now — the per-corner path is wired up in a later
            // pass once the uniform case is verified in the demo app.
            SetClip((int)x, (int)y, (int)w, (int)h);
            return;
        }

        if (TryPushLayerWithMask(geomPtr))
        {
            _clipStack.Push((ClipKind.GeometryLayer, geomPtr));
        }
        else
        {
            // PushLayer failed — release the geometry and fall back so we don't
            // leak the resource or leave the clip stack desynchronised.
            Marshal.Release(geomPtr);
            SetClip((int)x, (int)y, (int)w, (int)h);
        }
    }

    public void SetClipPath(IPathBuilder path)
    {
        if (path is not D2DPathBuilder d2dPath)
            return;

        if (!d2dPath.IsClosed)
            d2dPath.Close();
        if (d2dPath.Geometry is not { } geom)
            return;

        // Per-path PushLayer still needs a raw geometry IntPtr; until the
        // ID2D1PathGeometry → IntPtr conversion is plumbed, fall back to the
        // geometry's axis-aligned bounding box.
        int hr = geom.GetBounds(IntPtr.Zero, out var bounds);
        Marshal.ThrowExceptionForHR(hr);
        _rt.PushAxisAlignedClip(in bounds, D2D1_ANTIALIAS_MODE.PerPrimitive);
        _clipStack.Push((ClipKind.AxisAligned, IntPtr.Zero));
    }

    /// <summary>
    /// Layout-compatible copy of D2D1_LAYER_PARAMETERS used for the vtable call.
    /// We use a private struct so the source-generated marshaller never touches
    /// it — the embedded GeometricMask IntPtr stays untouched.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct LayerParametersRaw
    {
        public D2D1_RECT_F ContentBounds;
        public IntPtr GeometricMask;
        public int MaskAntialiasMode;
        public D2D1_MATRIX_3X2_F MaskTransform;
        public float Opacity;
        public IntPtr OpacityBrush;
        public int LayerOptions;
    }

    /// <summary>
    /// Dispatch PushLayer through the render target's vtable, sidestepping the
    /// source-generated COM marshaller. Returns false on any failure so the
    /// caller can fall back to the axis-aligned clip path.
    /// </summary>
    private unsafe bool TryPushLayerWithMask(IntPtr geometryPtr)
    {
        IntPtr rtPtr = IntPtr.Zero;
        try
        {
            // Use the source-gen-aware marshaller. Marshal.GetIUnknownForObject
            // returns garbage for [GeneratedComInterface] objects (SYSLIB1099).
            rtPtr = (IntPtr)ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged(_rt);
            if (rtPtr == IntPtr.Zero)
                return false;

            var layerParams = new LayerParametersRaw
            {
                ContentBounds = new D2D1_RECT_F(
                    float.NegativeInfinity,
                    float.NegativeInfinity,
                    float.PositiveInfinity,
                    float.PositiveInfinity
                ),
                GeometricMask = geometryPtr,
                MaskAntialiasMode = (int)D2D1_ANTIALIAS_MODE.PerPrimitive,
                MaskTransform = D2D1_MATRIX_3X2_F.Identity,
                Opacity = 1f,
                OpacityBrush = IntPtr.Zero,
                LayerOptions = (int)D2D1_LAYER_OPTIONS.None,
            };

            // Vtable layout for ID2D1RenderTarget:
            //   0..2  IUnknown (QueryInterface, AddRef, Release)
            //   3     ID2D1Resource::GetFactory
            //   4..   ID2D1RenderTarget methods (CreateBitmap is #1 at slot 4)
            //   40    PushLayer (the 37th method of ID2D1RenderTarget)
            IntPtr* vtbl = *(IntPtr**)rtPtr;
            var pushLayer = (delegate* unmanaged[Stdcall]<IntPtr, LayerParametersRaw*, IntPtr, void>)vtbl[40];
            pushLayer(rtPtr, &layerParams, IntPtr.Zero); // null layer = D2D manages it (Win8+)
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (rtPtr != IntPtr.Zero)
                ComInterfaceMarshaller<ID2D1RenderTarget>.Free((void*)rtPtr);
        }
    }

    public void ResetClip()
    {
        if (_clipStack.Count == 0)
            return;
        var (kind, geomPtr) = _clipStack.Pop();
        switch (kind)
        {
            case ClipKind.AxisAligned:
                _rt.PopAxisAlignedClip();
                break;
            case ClipKind.GeometryLayer:
                _rt.PopLayer();
                if (geomPtr != IntPtr.Zero)
                    Marshal.Release(geomPtr);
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
            ContentBounds = new D2D1_RECT_F(
                float.NegativeInfinity,
                float.NegativeInfinity,
                float.PositiveInfinity,
                float.PositiveInfinity
            ),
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
    // True Gaussian path via ID2D1DeviceContext + CLSID_D2D1GaussianBlur is the
    // long-term home for high-blur shadows (Phase 4 glassmorphism). The interim
    // implementation here approximates the convolution with concentric rounded
    // rectangles whose alpha follows the actual Gaussian profile
    //   I(d) = baseAlpha * exp(-d² / (2 * sigma²))
    // with sigma = blur / 3 (the CSS blur-radius → D2D stddev relationship).
    //
    // Layer i (for i in [1, N]) extends to distance d_i = i * blur / N from the
    // original rectangle and carries incremental alpha a_i = I(d_{i-1}) - I(d_i).
    // Painting outer-to-inner accumulates those increments so each pixel at
    // distance d ends up with cumulative alpha approximately equal to I(d).
    // With N=8 the visible banding from the previous linear ramp disappears
    // even at large blur radii.

    public void DrawBoxShadow(float x, float y, float w, float h, float radius, BoxShadow shadow)
    {
        if (shadow.IsNone || shadow.Inset || shadow.Color.A == 0)
            return;

        float blur = MathF.Max(shadow.BlurRadius, 0);
        // Scale the layer count with the blur radius so each concentric slice is
        // ~2px wide — a fixed 8 layers bands visibly once the blur exceeds ~24px
        // (e.g. the High elevation 72px ramp showed distinct grey rings).
        int layers = Math.Clamp((int)MathF.Ceiling(blur / 2f), 8, 64);
        float spread = shadow.SpreadRadius;
        float ox = shadow.OffsetX;
        float oy = shadow.OffsetY;
        byte baseAlpha = shadow.Color.A;

        // Zero-blur shadow: a single solid rect, optionally spread out.
        if (blur == 0)
        {
            float expand = spread;
            var color = new Color(shadow.Color.R, shadow.Color.G, shadow.Color.B, baseAlpha);
            FillRoundedRect(x + ox - expand, y + oy - expand, w + expand * 2, h + expand * 2, radius + expand, color);
            return;
        }

        float sigma = blur / 3f;
        float twoSigmaSquared = 2f * sigma * sigma;
        float baseAlphaF = baseAlpha;

        // Iterate outer-to-inner. Each layer adds incremental opacity equal to
        // the slice of the Gaussian PDF integral between successive radii.
        for (int i = layers; i >= 1; i--)
        {
            float dOuter = i * blur / layers;
            float dInner = (i - 1) * blur / layers;
            float intensityOuter = baseAlphaF * MathF.Exp(-(dOuter * dOuter) / twoSigmaSquared);
            float intensityInner = baseAlphaF * MathF.Exp(-(dInner * dInner) / twoSigmaSquared);
            float layerAlphaF = intensityInner - intensityOuter;
            if (layerAlphaF < 0.5f)
                continue; // sub-pixel slice — paint would be invisible
            byte alpha = (byte)MathF.Min(255f, MathF.Round(layerAlphaF));

            float expand = spread + dOuter;
            var color = new Color(shadow.Color.R, shadow.Color.G, shadow.Color.B, alpha);
            FillRoundedRect(x + ox - expand, y + oy - expand, w + expand * 2, h + expand * 2, radius + expand, color);
        }
    }

    // ── Transforms ──

    public void Translate(float dx, float dy)
    {
        _currentTransform = D2D1_MATRIX_3X2_F.Multiply(_currentTransform, D2D1_MATRIX_3X2_F.Translation(dx, dy));
        _rt.SetTransform(in _currentTransform);
    }

    public void Scale(float sx, float sy)
    {
        _currentTransform = D2D1_MATRIX_3X2_F.Multiply(_currentTransform, D2D1_MATRIX_3X2_F.Scaling(sx, sy));
        _rt.SetTransform(in _currentTransform);
    }

    public void Rotate(float angle)
    {
        _currentTransform = D2D1_MATRIX_3X2_F.Multiply(_currentTransform, D2D1_MATRIX_3X2_F.Rotation(angle));
        _rt.SetTransform(in _currentTransform);
    }

    public void ResetTransform()
    {
        _currentTransform = D2D1_MATRIX_3X2_F.Identity;
        _rt.SetTransform(in _currentTransform);
    }

    public (float X, float Y) TransformPoint(float x, float y)
    {
        var m = _currentTransform;
        return (x * m.M11 + y * m.M21 + m.M31, x * m.M12 + y * m.M22 + m.M32);
    }

    // ── Selective corner rounding ──

    public void FillRoundedRectSides(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundLeft,
        bool roundRight
    )
    {
        radius = ClampRadius(radius, w, h);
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

    public void FillRoundedRectTopBottom(
        float x,
        float y,
        float w,
        float h,
        float radius,
        Color color,
        bool roundTop,
        bool roundBottom
    )
    {
        radius = ClampRadius(radius, w, h);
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

    /// <summary>Clear cached GPU resources (call on device loss or theme change).</summary>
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

        // Measurements depend on text-format state, so they must follow the
        // formats out the door — a stale entry from a previous font/family
        // would silently mis-size every cached string.
        _measureCache.Clear();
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
            if (geomPtr != IntPtr.Zero)
                Marshal.Release(geomPtr);
        }
        _clipStack.Clear();

        // Don't dispose the render target -- D2DRenderTargetManager owns it
    }
}
