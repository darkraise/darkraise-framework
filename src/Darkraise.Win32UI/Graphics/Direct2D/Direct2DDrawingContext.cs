namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

/// <summary>
/// <see cref="IDrawingContext"/> implementation backed by Direct2D.
/// Wraps an <see cref="ID2D1RenderTarget"/> and delegates all rendering through D2D COM calls.
/// Brushes are cached by ARGB key; call <see cref="ClearBrushCache"/> on device loss.
/// </summary>
internal sealed partial class Direct2DDrawingContext : IDrawingContext
{
    private enum ClipKind
    {
        AxisAligned,
        GeometryLayer,
        OpacityLayer,
    }

    // Records everything needed to re-push a clip/layer after SuspendClips —
    // CopyFromRenderTarget (backdrop blur) fails while any clip or layer is active.
    private readonly struct ClipEntry(
        ClipKind kind,
        IntPtr geomPtr,
        D2D1_RECT_F rect,
        float opacity,
        D2D1_MATRIX_3X2_F transform,
        D2D1_ANTIALIAS_MODE antialiasMode = D2D1_ANTIALIAS_MODE.PerPrimitive
    )
    {
        public readonly ClipKind Kind = kind;
        public readonly IntPtr GeomPtr = geomPtr;
        public readonly D2D1_RECT_F Rect = rect;
        public readonly float Opacity = opacity;
        public readonly D2D1_ANTIALIAS_MODE AntialiasMode = antialiasMode;

        // In force when the entry was pushed: its coordinates are in it.
        public readonly D2D1_MATRIX_3X2_F Transform = transform;
    }

    private readonly ID2D1RenderTarget _rt;
    private readonly D2DDeviceContextHelper? _deviceContext;
    private readonly D2DRenderTargetManager? _renderTargetManager;
    private Dictionary<int, ID2D1SolidColorBrush> _brushCache = [];
    private Dictionary<int, ID2D1SolidColorBrush> _brushCachePrev = [];

    // Gradient resources follow the same generational scheme as solid brushes. The stop
    // collection holds the GPU-side colour ramp and is keyed on the stops alone, so a resize
    // rebuilds only the cheap brush; the brush is keyed on the stops AND its endpoints, which
    // are stable frame to frame for a control that is not being resized.
    private Dictionary<GradientStopsKey, IntPtr> _gradientStopsCache = [];
    private Dictionary<GradientStopsKey, IntPtr> _gradientStopsCachePrev = [];
    private Dictionary<GradientBrushKey, IntPtr> _gradientBrushCache = [];
    private Dictionary<GradientBrushKey, IntPtr> _gradientBrushCachePrev = [];

    // Checkerboard brushes, keyed on the two tones' ARGB, in the same two generations. The square and the origin are
    // the brush's transform, set on every fill, so a pan or a zoom never builds another.
    private Dictionary<(int Base, int Alternate), IntPtr> _checkerBrushCache = [];
    private Dictionary<(int Base, int Alternate), IntPtr> _checkerBrushCachePrev = [];
    private readonly Dictionary<
        (string Family, float Size, int Style, int HAlign, int VAlign, bool Wrap, bool Trim, IntPtr Collection),
        IDWriteTextFormat
    > _textFormatCache = [];

    // Measure results cached by (text, format key). Eliminates the per-call
    // IDWriteTextLayout COM allocation that previously dominated hit-test loops.
    // Bounded and evicted least-recently-used, so a full screen of diff text stays
    // cached while one-off strings (log views, table cells) age out behind it.
    internal const int MaxMeasureCacheEntries = 2048;

    // A longer text is measured anew each time: as keys, the parts of a long value being edited would hold megabytes each.
    internal const int MaxMeasureCacheLength = 4096;

    // Text formats belong to this context and include the resolved font collection. Reusing
    // the format identity keeps color and origin out of the layout key. Release layouts first.
    internal const int MaxLayoutCacheEntries = 384;

    private readonly record struct LayoutKey(string Text, IDWriteTextFormat Format, float Width, float Height);

    // Each layout carries the text draw that last used it, counted by _textDraws.
    private readonly NativeLru<LayoutKey, (IDWriteTextLayout Layout, long Used)> _textLayoutCache = new(
        MaxLayoutCacheEntries,
        entry =>
        {
            var l = entry.Layout;
            ComHelper.Release(ref l);
        }
    );
    private readonly NativeLru<(string Text, IDWriteTextFormat Format, float MaxWidth), (float W, float H)> _measureCache = new(
        MaxMeasureCacheEntries
    );
    private int _measureCacheHits;

    // A one-off log or editor line should use DrawText without evicting a hot layout.
    // Fingerprints control admission only. A hit always compares the complete LayoutKey.
    // Keep an entire working set through the second pass, even when unrelated
    // hashes map to the same bucket. One-off strings are never retained here.
    // Each fingerprint maps to the text draw that last missed with it.
    private readonly Dictionary<int, long> _seenText = [];
    private readonly int[] _recentText = new int[512];
    private int _nextText;
    private long _textDraws;
    internal int LayoutCacheCountForTest => _textLayoutCache.Count;
    internal int LayoutCacheHitsForTest { get; private set; }
    internal int LayoutsCreatedForTest { get; private set; }

    internal int MeasureCacheCountForTest => _measureCache.Count;

    internal int MeasureCacheHitsForTest => _measureCacheHits;

    private readonly Stack<(D2D1_MATRIX_3X2_F Transform, int ClipDepth)> _stateStack = [];
    private readonly Stack<ClipEntry> _clipStack = [];

    // Geometries are immutable. The cache and each pushed layer own separate COM
    // references so evicting an in-use mask cannot invalidate a nested clip.
    internal const int MaxRoundedMasks = 64;
    private readonly NativeLru<(float X, float Y, float W, float H, CornerRadius Radius), IntPtr> _roundedMasks = new(
        MaxRoundedMasks,
        static mask => Marshal.Release(mask)
    );
    internal int RoundedMaskCountForTest => _roundedMasks.Count;
    internal int RoundedMaskHitsForTest { get; private set; }
    private D2D1_MATRIX_3X2_F _currentTransform = D2D1_MATRIX_3X2_F.Identity;
    private readonly Dictionary<int, ID2D1StrokeStyle> _strokeStyleCache = [];

    // Dashed stroke styles (FX-05) live in a separate bounded LRU, keyed by dash pattern + offset +
    // cap/join, so an animated marching-ants offset can never grow this cache unboundedly the way a
    // plain Dictionary would (a distinct offset every frame = a distinct native style every frame).
    private readonly StrokeStyleLru<ID2D1StrokeStyle> _dashStrokeStyleCache = new(
        capacity: 32,
        release: static style =>
        {
            var s = style;
            ComHelper.Release(ref s);
        }
    );

    /// <summary>Number of native dashed stroke styles currently cached. Test hook for the LRU bound.</summary>
    internal int NativeStrokeStyleCount => _dashStrokeStyleCache.Count;

    /// <summary>Native checkerboard brushes currently cached. Test hook for the cache.</summary>
    internal int CheckerboardBrushCountForTest => _checkerBrushCache.Count + _checkerBrushCachePrev.Count;

    public Direct2DDrawingContext(
        ID2D1RenderTarget renderTarget,
        D2DDeviceContextHelper? deviceContext,
        D2DRenderTargetManager? renderTargetManager
    )
    {
        _rt = renderTarget;
        _deviceContext = deviceContext;
        _renderTargetManager = renderTargetManager;
    }

    /// <summary>
    /// Reset per-frame state while preserving cached resources (brushes, formats, styles).
    /// Called at the start of each paint after BeginDraw — the render target's internal
    /// clip/layer state is already clean from BeginDraw, so just clear our tracking stacks.
    /// </summary>
    internal void BeginFrame()
    {
        // Release any held geometry pointers from the previous frame
        foreach (var entry in _clipStack)
        {
            if (entry.GeomPtr != IntPtr.Zero)
                Marshal.Release(entry.GeomPtr);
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

        ReleaseAll(_gradientBrushCachePrev);
        (_gradientBrushCache, _gradientBrushCachePrev) = (_gradientBrushCachePrev, _gradientBrushCache);

        ReleaseAll(_gradientStopsCachePrev);
        (_gradientStopsCache, _gradientStopsCachePrev) = (_gradientStopsCachePrev, _gradientStopsCache);

        ReleaseAll(_checkerBrushCachePrev);
        (_checkerBrushCache, _checkerBrushCachePrev) = (_checkerBrushCachePrev, _checkerBrushCache);

        // Grayscale AA works correctly inside opacity layers (PushLayer);
        // ClearType requires opaque background knowledge and breaks in composited layers.
        _rt.SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.Grayscale);
        ImageBytesDrawnThisFrame = 0;
        SweepDeadImages();
        _textShadows.BeginFrame();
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

    /// <summary>
    /// One fill through a wrapping 2x2 bitmap brush, one texel per square, instead of one fill per square: a 4 px
    /// checkerboard over a 4K surface is about 260,000 squares. Falls back to the per-square fill if Direct2D refuses
    /// the bitmap or the brush.
    /// </summary>
    public unsafe void FillCheckerboard(
        float x,
        float y,
        float w,
        float h,
        float originX,
        float originY,
        float square,
        Color baseTone,
        Color alternate
    )
    {
        if (w <= 0 || h <= 0 || square <= 0)
            return;
        var brushPtr = GetCheckerboardBrush(baseTone, alternate);
        if (brushPtr == IntPtr.Zero)
        {
            CheckerboardFill.FillSquares(this, x, y, w, h, originX, originY, square, baseTone, alternate);
            return;
        }

        var transform = new D2D1_MATRIX_3X2_F
        {
            M11 = square,
            M22 = square,
            M31 = originX,
            M32 = originY,
        };
        var rect = new D2D1_RECT_F(x, y, x + w, y + h);
        IntPtr rtPtr = (IntPtr)ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged(_rt);
        if (rtPtr == IntPtr.Zero)
        {
            CheckerboardFill.FillSquares(this, x, y, w, h, originX, originY, square, baseTone, alternate);
            return;
        }
        try
        {
            // ID2D1Brush::SetTransform is the brush's second method: 3 (IUnknown) + 1 (Resource.GetFactory) + 2 - 1 = 5.
            IntPtr* brushVtbl = *(IntPtr**)brushPtr;
            ((delegate* unmanaged[Stdcall]<IntPtr, D2D1_MATRIX_3X2_F*, void>)brushVtbl[5])(brushPtr, &transform);

            // FillRectangle is the 14th method of ID2D1RenderTarget: 3 (IUnknown) + 1 (Resource.GetFactory) + 14 - 1 = 17.
            IntPtr* vtbl = *(IntPtr**)rtPtr;
            ((delegate* unmanaged[Stdcall]<IntPtr, D2D1_RECT_F*, IntPtr, void>)vtbl[17])(rtPtr, &rect, brushPtr);
        }
        finally
        {
            ComInterfaceMarshaller<ID2D1RenderTarget>.Free((void*)rtPtr);
        }
    }

    /// <summary>
    /// The cached checkerboard brush for these two tones, created on first use; <see cref="IntPtr.Zero"/> if Direct2D
    /// refuses, so the caller can fall back. Ownership stays with the cache.
    /// </summary>
    private unsafe IntPtr GetCheckerboardBrush(Color baseTone, Color alternate)
    {
        var key = (baseTone.ToArgb(), alternate.ToArgb());
        if (_checkerBrushCache.TryGetValue(key, out var cached))
            return cached;
        if (_checkerBrushCachePrev.Remove(key, out cached))
        {
            _checkerBrushCache[key] = cached;
            return cached;
        }

        uint b = PremultipliedBgra(baseTone);
        // The contract paints the base under every square, so the alternate texel is the alternate over the base: one
        // fill then matches the per-square fallback even for a translucent alternate.
        uint a = Over(PremultipliedBgra(alternate), b);
        // Row 0: alternate, base; row 1: base, alternate. Texel (0, 0) is the square at the origin, whose row and
        // column agree in parity.
        uint* texels = stackalloc uint[4] { a, b, b, a };
        // 96 DPI, so one texel is one DIP before the brush transform scales it to the square.
        var props = new D2D1_BITMAP_PROPERTIES
        {
            PixelFormat = new D2D1_PIXEL_FORMAT { Format = DxgiFormat.B8G8R8A8_UNORM, AlphaMode = D2D1_ALPHA_MODE.Premultiplied },
            DpiX = 96f,
            DpiY = 96f,
        };
        int hr = _rt.CreateBitmap(new D2D1_SIZE_U(2, 2), (IntPtr)texels, 8, (IntPtr)(&props), out var bitmap);
        if (hr < 0 || bitmap == IntPtr.Zero)
            return IntPtr.Zero;
        try
        {
            var brushProps = new D2D1_BITMAP_BRUSH_PROPERTIES
            {
                ExtendModeX = 1, // D2D1_EXTEND_MODE_WRAP
                ExtendModeY = 1, // D2D1_EXTEND_MODE_WRAP
                InterpolationMode = 0, // D2D1_BITMAP_INTERPOLATION_MODE_NEAREST_NEIGHBOR: squares keep hard edges
            };
            hr = _rt.CreateBitmapBrush(bitmap, (IntPtr)(&brushProps), IntPtr.Zero, out var brush);
            if (hr < 0 || brush == IntPtr.Zero)
                return IntPtr.Zero;
            _checkerBrushCache[key] = brush;
            return brush;
        }
        finally
        {
            // The brush holds its own reference to the bitmap.
            Marshal.Release(bitmap);
        }
    }

    private static uint PremultipliedBgra(Color color)
    {
        uint alpha = color.A;
        uint r = ((color.R * alpha) + 127) / 255;
        uint g = ((color.G * alpha) + 127) / 255;
        uint b = ((color.B * alpha) + 127) / 255;
        return b | (g << 8) | (r << 16) | (alpha << 24);
    }

    private static uint Over(uint top, uint bottom)
    {
        uint inverse = 255 - (top >> 24);
        uint result = 0;
        for (int shift = 0; shift < 32; shift += 8)
        {
            uint t = (top >> shift) & 0xFF;
            uint u = (bottom >> shift) & 0xFF;
            result |= Math.Min(255u, t + (((u * inverse) + 127) / 255)) << shift;
        }
        return result;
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
            ((IDrawingContext)this).FillRoundedRect(x, y, w, h, radius, stops[0].Color);
            return;
        }

        // D2D's rounded-rect primitive carries one radius pair, so asymmetric corners have to come
        // from the clip: mask to the per-corner figure and fill it square.
        if (!radius.IsUniform && radius.HasRounding)
        {
            using var path = new D2DPathBuilder();
            ((IPathBuilder)path).AddRoundedRect(x, y, w, h, radius);
            SetClipPath(path);
            try
            {
                FillRoundedRectGradient(x, y, w, h, CornerRadius.Zero, gradient);
            }
            finally
            {
                ResetClip();
            }
            return;
        }

        var startPoint = new D2D1_POINT_2F(x + gradient.Start.X * w, y + gradient.Start.Y * h);
        var endPoint = new D2D1_POINT_2F(x + gradient.End.X * w, y + gradient.End.Y * h);

        // Both the stop collection and the brush used to be created and released on every
        // single fill, so a static gradient paid for two COM object constructions per frame.
        var brushPtr = GetGradientBrush(stops, startPoint, endPoint);
        if (brushPtr == IntPtr.Zero)
        {
            FillFallback(x, y, w, h, radius, gradient);
            return;
        }

        IntPtr rtPtr = IntPtr.Zero;
        try
        {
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
            // The brush and its stop collection stay in the cache; only the marshalled render
            // target wrapper is per-call.
            if (rtPtr != IntPtr.Zero)
                ComInterfaceMarshaller<ID2D1RenderTarget>.Free((void*)rtPtr);
        }
    }

    /// <summary>
    /// Returns a cached linear-gradient brush for these stops and endpoints, creating it (and
    /// its stop collection) on first use. Returns <see cref="IntPtr.Zero"/> if D2D refuses, so
    /// the caller can fall back. Ownership stays with the cache.
    /// </summary>
    private IntPtr GetGradientBrush(ReadOnlySpan<GradientStop> stops, D2D1_POINT_2F start, D2D1_POINT_2F end)
    {
        var brushKey = new GradientBrushKey(stops, start, end);

        if (_gradientBrushCache.TryGetValue(brushKey, out var cached))
            return cached;

        if (_gradientBrushCachePrev.Remove(brushKey, out cached))
        {
            _gradientBrushCache[brushKey] = cached;
            return cached;
        }

        var stopsCol = GetGradientStops(stops);
        if (stopsCol == IntPtr.Zero)
            return IntPtr.Zero;

        var brushProps = new D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES { StartPoint = start, EndPoint = end };

        IntPtr brushPtr;
        unsafe
        {
            int hr = _rt.CreateLinearGradientBrush((IntPtr)(&brushProps), IntPtr.Zero, stopsCol, out brushPtr);
            if (hr != 0 || brushPtr == IntPtr.Zero)
                return IntPtr.Zero;
        }

        _gradientBrushCache[brushKey] = brushPtr;
        return brushPtr;
    }

    private IntPtr GetGradientStops(ReadOnlySpan<GradientStop> stops)
    {
        var key = new GradientStopsKey(stops);

        if (_gradientStopsCache.TryGetValue(key, out var cached))
            return cached;

        if (_gradientStopsCachePrev.Remove(key, out cached))
        {
            _gradientStopsCache[key] = cached;
            return cached;
        }

        // The marshalled D2D1_GRADIENT_STOP struct is blittable, so a pinned array is enough —
        // no copying through the COM marshaller.
        var nativeStops = new D2D1_GRADIENT_STOP[stops.Length];
        for (int i = 0; i < stops.Length; i++)
        {
            nativeStops[i].Position = stops[i].Position;
            nativeStops[i].Color = D2D1_COLOR_F.FromColor(stops[i].Color);
        }

        var pin = System.Runtime.InteropServices.GCHandle.Alloc(nativeStops, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            int hr = _rt.CreateGradientStopCollection(pin.AddrOfPinnedObject(), (uint)nativeStops.Length, 0, 0, out var stopsCol);
            if (hr != 0 || stopsCol == IntPtr.Zero)
                return IntPtr.Zero;

            _gradientStopsCache[key] = stopsCol;
            return stopsCol;
        }
        finally
        {
            pin.Free();
        }
    }

    private static void ReleaseAll<TKey>(Dictionary<TKey, IntPtr> cache)
        where TKey : notnull
    {
        foreach (var ptr in cache.Values)
        {
            if (ptr != IntPtr.Zero)
                System.Runtime.InteropServices.Marshal.Release(ptr);
        }

        cache.Clear();
    }

    /// <summary>Identity of a gradient ramp: the stop list, compared by value.</summary>
    private readonly struct GradientStopsKey : IEquatable<GradientStopsKey>
    {
        private readonly GradientStop[] _stops;
        private readonly int _hash;

        public GradientStopsKey(ReadOnlySpan<GradientStop> stops)
        {
            _stops = stops.ToArray();

            var hash = new HashCode();
            foreach (var stop in _stops)
            {
                hash.Add(stop.Position);
                hash.Add(stop.Color.ToArgb());
            }

            _hash = hash.ToHashCode();
        }

        public bool Equals(GradientStopsKey other)
        {
            if (_hash != other._hash || _stops.Length != other._stops.Length)
                return false;

            for (int i = 0; i < _stops.Length; i++)
            {
                if (_stops[i] != other._stops[i])
                    return false;
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is GradientStopsKey other && Equals(other);

        public override int GetHashCode() => _hash;
    }

    /// <summary>Identity of a gradient brush: its ramp plus the endpoints it was built with.</summary>
    private readonly struct GradientBrushKey : IEquatable<GradientBrushKey>
    {
        private readonly GradientStopsKey _stops;
        private readonly float _startX;
        private readonly float _startY;
        private readonly float _endX;
        private readonly float _endY;

        public GradientBrushKey(ReadOnlySpan<GradientStop> stops, D2D1_POINT_2F start, D2D1_POINT_2F end)
        {
            _stops = new GradientStopsKey(stops);
            _startX = start.X;
            _startY = start.Y;
            _endX = end.X;
            _endY = end.Y;
        }

        public bool Equals(GradientBrushKey other) =>
            _startX == other._startX
            && _startY == other._startY
            && _endX == other._endX
            && _endY == other._endY
            && _stops.Equals(other._stops);

        public override bool Equals(object? obj) => obj is GradientBrushKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_stops, _startX, _startY, _endX, _endY);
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

    // ── Dashed stroke operations (FX-05) ──

    public void DrawRectangle(float x, float y, float w, float h, Color color, float thickness, in DashStyle dash)
    {
        if (dash.IsSolid)
        {
            DrawRectangle(x, y, w, h, color, thickness);
            return;
        }
        if (color.A == 0 || thickness <= 0f)
            return;
        float half = thickness / 2f;
        var rect = new D2D1_RECT_F(x + half, y + half, x + w - half, y + h - half);
        _rt.DrawRectangle(in rect, GetBrush(color), thickness, ResolveDashStrokeStyle(in dash, 0, 0));
    }

    public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness, in DashStyle dash)
    {
        if (dash.IsSolid)
        {
            DrawLine(x1, y1, x2, y2, color, thickness);
            return;
        }
        if (color.A == 0 || thickness <= 0f)
            return;
        _rt.DrawLine(
            new D2D1_POINT_2F(x1, y1),
            new D2D1_POINT_2F(x2, y2),
            GetBrush(color),
            thickness,
            ResolveDashStrokeStyle(in dash, 0, 0)
        );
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
        bool wordWrap = false,
        bool trim = false
    )
    {
        // Cascadia Mono -> Consolas when the former isn't installed (design-system.md §4); every
        // other family passes through unchanged.
        fontFamily = FontRegistry.ResolveMonoFallback(fontFamily);

        var collection = FontRegistry.CollectionFor(fontFamily);
        var key = (fontFamily, fontSize, fontStyle, hAlign, vAlign, wordWrap, trim, collection);
        if (_textFormatCache.TryGetValue(key, out var cached))
            return cached;

        // fontStyle: bit 0 = bold, bit 1 = italic, bits 8-11 = the stretch, bit 12 = a web page's text, bits 16+ =
        // an explicit DWRITE weight (100-900).
        int wbits = (fontStyle >> 16) & 0x3FF;
        var weight =
            wbits >= 100 ? (DWRITE_FONT_WEIGHT)wbits
            : (fontStyle & 1) != 0 ? DWRITE_FONT_WEIGHT.Bold
            : DWRITE_FONT_WEIGHT.Normal;
        var style = (fontStyle & 2) != 0 ? DWRITE_FONT_STYLE.Italic : DWRITE_FONT_STYLE.Normal;

        int hr = D2DFactoryManager.DWriteFactory.CreateTextFormat(
            fontFamily,
            collection,
            (int)weight,
            (int)style,
            DirectWriteShaper.StretchOf(fontStyle),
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
        SymbolFallback.Use(format, fontStyle);

        if (trim)
            DWriteTextMeasurer.ApplyEllipsisTrimming(format);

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
        bool wordWrap = false,
        bool trim = false
    )
    {
        var format = GetTextFormat(fontFamily, fontSize, fontStyle, hAlign, vAlign, wordWrap, trim);
        bool underline = (fontStyle & UnderlineStyleBit) != 0 && text.Length > 0;
        bool isPageText = (fontStyle & FontStyleBits.PageText) != 0;
        bool emoji = isPageText && EmojiSequences.Find(text).Count > 0;
        int options = isPageText ? 2 | 4 : 2; // D2D1_DRAW_TEXT_OPTIONS_CLIP to prevent text overflow, ENABLE_COLOR_FONT
        // DrawText computes the box from its edges. Match its floating-point rounding
        // at fractional origins for alignment, wrapping and ellipsis.
        var rect = new D2D1_RECT_F(x, y, x + w, y + h);
        if (underline || emoji || (text.Length is > 0 and <= 256 && w > 0 && h > 0 && float.IsFinite(w) && float.IsFinite(h)))
        {
            var key = new LayoutKey(text, format, underline ? w : x + w - x, underline ? h : y + h - y);
            if (FindLayout(key, underline, emoji) is { } layout)
            {
                _rt.DrawTextLayout(new D2D1_POINT_2F(x, y), layout, GetBrush(color), options);
                return;
            }
        }
        _rt.DrawText(text, (uint)text.Length, format, in rect, GetBrush(color), options, 0);
    }

    /// <summary>Bit 2 of the fontStyle bitfield (bit 0 bold, bit 1 italic, bits 16+ an explicit
    /// weight). The first of the documented free bits.</summary>
    internal const int UnderlineStyleBit = 4;

    private IDWriteTextLayout? FindLayout(LayoutKey key, bool underline, bool emoji)
    {
        long now = ++_textDraws;
        ref var cached = ref _textLayoutCache.Find(key);
        if (!Unsafe.IsNullRef(ref cached))
        {
            cached.Used = now;
            LayoutCacheHitsForTest++;
            return cached.Layout;
        }

        // An underline and a part's own font are properties of a layout, so even a single draw requires one.
        if (!underline && !emoji)
        {
            int hash = key.GetHashCode() | int.MinValue; // zero means empty
            ref long seen = ref CollectionsMarshal.GetValueRefOrAddDefault(_seenText, hash, out bool known);
            long before = seen;
            seen = now;
            if (!known)
            {
                ref int oldest = ref _recentText[_nextText];
                if (oldest != 0)
                    _seenText.Remove(oldest);
                oldest = hash;
                _nextText = (_nextText + 1) % _recentText.Length;
                return null;
            }

            // A full cache gives up its least recently drawn layout only to a text that has come
            // back since that layout was drawn. With more recurring texts than the cache holds,
            // each admission would otherwise evict a layout the same pass still needs, and every
            // draw would build one. The texts that do not fit keep using DrawText.
            if (_textLayoutCache.TryPeekEvicted(out var last) && last.Used >= before)
                return null;
        }

        int hr = D2DFactoryManager.DWriteFactory.CreateTextLayout(
            key.Text,
            (uint)key.Text.Length,
            key.Format,
            MathF.Max(0f, key.Width),
            MathF.Max(0f, key.Height),
            out var layout
        );
        Marshal.ThrowExceptionForHR(hr);
        LayoutsCreatedForTest++;
        try
        {
            if (underline)
                Marshal.ThrowExceptionForHR(layout.SetUnderline(1, DWRITE_TEXT_RANGE.All((uint)key.Text.Length)));
            if (emoji)
                EmojiSequences.UseEmojiFont(layout, key.Text);
            _textLayoutCache.Add(key, (layout, now));
            return layout;
        }
        catch
        {
            ComHelper.Release(ref layout);
            throw;
        }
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
        // Shared with DWriteTextMeasurer — see DWriteTextMeasurer.ClampLayoutMaxWidth's doc comment
        // for the full rationale. Clamped BEFORE the cache key below so every degenerate width
        // collapses onto one cache entry instead of growing the cache unbounded as a squeezed
        // control keeps shrinking.
        maxWidth = DWriteTextMeasurer.ClampLayoutMaxWidth(maxWidth);

        var format = GetTextFormat(fontFamily, fontSize, fontStyle, wordWrap: wordWrap);
        var key = (text, format, maxWidth);
        if (_measureCache.TryGet(key, out var cached))
        {
            _measureCacheHits++;
            return cached;
        }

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
            if ((fontStyle & FontStyleBits.PageText) != 0)
                EmojiSequences.UseEmojiFont(layout, text);
            Marshal.ThrowExceptionForHR(layout.GetMetrics(out var metrics));
            result = (metrics.WidthIncludingTrailingWhitespace, metrics.Height);
        }
        finally
        {
            ComHelper.Release(ref layout);
        }

        if (text.Length <= MaxMeasureCacheLength)
            _measureCache.Add(key, result);
        return result;
    }

    // ── Paths ──

    public IPathBuilder CreatePath() => new D2DPathBuilder();

    private readonly NativeLru<ShapePath, D2DPathBuilder> _shapePaths = new(64, static path => path.Dispose());
    internal int ShapePathCountForTest => _shapePaths.Count;

    // Borrowed for one immediate call. SetClipPath takes its own reference to
    // the geometry, so eviction cannot invalidate an active mask.
    internal D2DPathBuilder GetShapePath(ShapePath shape)
    {
        if (_shapePaths.TryGet(shape, out var cached))
            return cached;
        var path = new D2DPathBuilder();
        try
        {
            shape.Build(path);
            path.Close();
            _shapePaths.Add(shape, path);
            return path;
        }
        catch
        {
            path.Dispose();
            throw;
        }
    }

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

    /// <summary>Stroke the path described by <paramref name="path"/> with a dash pattern (FX-05).</summary>
    public void StrokePath(IPathBuilder path, Color color, float thickness, in DashStyle dash, int lineCap = 0, int lineJoin = 0)
    {
        if (dash.IsSolid)
        {
            StrokePath(path, color, thickness, lineCap, lineJoin);
            return;
        }

        if (path is not D2DPathBuilder d2dPath)
            return;

        if (!d2dPath.IsClosed)
            d2dPath.Close();
        if (d2dPath.Geometry is not { } geom)
            return;

        _rt.DrawGeometry(geom, GetBrush(color), thickness, ResolveDashStrokeStyle(in dash, lineCap, lineJoin));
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

    /// <summary>
    /// Resolve (creating and caching on a miss) the native dashed stroke style for
    /// <paramref name="dash"/> + cap/join. <c>D2D1_DASH_STYLE_CUSTOM</c> (5) selects the caller-supplied
    /// pattern passed via <c>ID2D1Factory.CreateStrokeStyle</c>'s dash-array parameter — mirrors
    /// <see cref="GetStrokeStyle"/>'s solid-style call, which passes <c>null, 0</c> for that same
    /// parameter.
    /// </summary>
    private ID2D1StrokeStyle ResolveDashStrokeStyle(in DashStyle dash, int lineCap, int lineJoin)
    {
        float offset = dash.Offset;
        // ReadOnlySpan can't cross the factory closure, and CreateStrokeStyle's dashes parameter is a
        // managed float[] (marshalled as LPArray) rather than a pointer+count pair — copy once here.
        float[] pattern = dash.Pattern.ToArray();

        return _dashStrokeStyleCache.GetOrCreate(
            in dash,
            lineCap,
            lineJoin,
            () =>
            {
                var props = new D2D1_STROKE_STYLE_PROPERTIES
                {
                    StartCap = (D2D1_CAP_STYLE)lineCap,
                    EndCap = (D2D1_CAP_STYLE)lineCap,
                    DashCap = (D2D1_CAP_STYLE)lineCap,
                    LineJoin = (D2D1_LINE_JOIN)lineJoin,
                    MiterLimit = 10f,
                    DashStyle = 5, // D2D1_DASH_STYLE_CUSTOM
                    DashOffset = offset,
                };
                int hr = D2DFactoryManager.D2DFactory.CreateStrokeStyle(in props, pattern, (uint)pattern.Length, out var style);
                Marshal.ThrowExceptionForHR(hr);
                return style;
            },
            out _
        );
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

            if (
                transform.M11 != _currentTransform.M11
                || transform.M12 != _currentTransform.M12
                || transform.M21 != _currentTransform.M21
                || transform.M22 != _currentTransform.M22
                || transform.M31 != _currentTransform.M31
                || transform.M32 != _currentTransform.M32
            )
            {
                _currentTransform = transform;
                _rt.SetTransform(in _currentTransform);
            }
        }
    }

    public void SetClip(int x, int y, int w, int h) => SetClip((float)x, y, w, h);

    public void SetClip(float x, float y, float w, float h) => SetClip(x, y, w, h, aliased: false);

    public void SetClip(float x, float y, float w, float h, bool aliased)
    {
        var rect = new D2D1_RECT_F(x, y, x + w, y + h);
        var mode = aliased ? D2D1_ANTIALIAS_MODE.Aliased : D2D1_ANTIALIAS_MODE.PerPrimitive;
        _rt.PushAxisAlignedClip(in rect, mode);
        _clipStack.Push(new ClipEntry(ClipKind.AxisAligned, IntPtr.Zero, rect, 0f, _currentTransform, mode));
    }

    public unsafe void Clear(Color color)
    {
        var clearColor = D2D1_COLOR_F.FromColor(color);
        _rt.Clear((IntPtr)(&clearColor));
    }

    public void SetClipRoundedRect(float x, float y, float w, float h, CornerRadius radius)
    {
        // No rounding requested — fast path through axis-aligned clip.
        if (!radius.HasRounding)
        {
            SetClip((int)x, (int)y, (int)w, (int)h);
            return;
        }

        var key = (x, y, w, h, radius);
        if (!_roundedMasks.TryGet(key, out var geomPtr))
        {
            geomPtr = CreateRoundedMask(x, y, w, h, radius);
            if (geomPtr == IntPtr.Zero)
            {
                SetClip((int)x, (int)y, (int)w, (int)h);
                return;
            }
            _roundedMasks.Add(key, geomPtr);
        }
        else
            RoundedMaskHitsForTest++;

        Marshal.AddRef(geomPtr);
        if (TryPushLayerWithMask(geomPtr))
            _clipStack.Push(new ClipEntry(ClipKind.GeometryLayer, geomPtr, default, 0f, _currentTransform));
        else
        {
            Marshal.Release(geomPtr);
            SetClip((int)x, (int)y, (int)w, (int)h);
        }
    }

    private static IntPtr CreateRoundedMask(float x, float y, float w, float h, CornerRadius radius)
    {
        // Build the rounded-rect geometry. The factory hands back a raw IntPtr,
        // so we never have to round-trip the geometry pointer through a
        // [GeneratedComInterface] struct field (which is the marshaling path
        // that previously corrupted PushLayer's GeometricMask).
        IntPtr geomPtr;
        if (radius.IsUniform)
        {
            // D2D clamps RadiusX/Y per axis, which would round an over-large radius into an
            // ellipse wider than it is tall; clamp uniformly so the corners stay circular.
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
            // Asymmetric corners have no rounded-rect primitive: trace the same per-corner figure the
            // matching fill uses (IPathBuilder.AddRoundedRect), so clip and fill agree corner for corner.
            using var path = new D2DPathBuilder();
            ((IPathBuilder)path).AddRoundedRect(x, y, w, h, radius);
            geomPtr = AcquireGeometryPointer(path);
        }
        return geomPtr;
    }

    public void SetClipPath(IPathBuilder path)
    {
        if (path is not D2DPathBuilder d2dPath)
            return;

        IntPtr geomPtr = AcquireGeometryPointer(d2dPath);
        if (geomPtr != IntPtr.Zero)
        {
            if (TryPushLayerWithMask(geomPtr))
            {
                _clipStack.Push(new ClipEntry(ClipKind.GeometryLayer, geomPtr, default, 0f, _currentTransform));
                return;
            }
            Marshal.Release(geomPtr);
        }

        // PushLayer unavailable — degrade to the geometry's axis-aligned bounding box rather than
        // leave the caller's paint unclipped.
        if (d2dPath.Geometry is not { } geom)
            return;
        int hr = geom.GetBounds(IntPtr.Zero, out var bounds);
        Marshal.ThrowExceptionForHR(hr);
        _rt.PushAxisAlignedClip(in bounds, D2D1_ANTIALIAS_MODE.PerPrimitive);
        _clipStack.Push(new ClipEntry(ClipKind.AxisAligned, IntPtr.Zero, bounds, 0f, _currentTransform));
    }

    /// <summary>
    /// Takes an owning raw reference to <paramref name="path"/>'s geometry for the vtable PushLayer
    /// call, closing the sink first (an open geometry cannot be rendered). The caller must release it:
    /// the clip stack does so when the entry is popped. Zero when the path has no geometry.
    /// </summary>
    private static unsafe IntPtr AcquireGeometryPointer(D2DPathBuilder path)
    {
        if (!path.IsClosed)
            path.Close();
        if (path.Geometry is not { } geom)
            return IntPtr.Zero;
        // Marshal.GetIUnknownForObject returns garbage for [GeneratedComInterface] objects
        // (SYSLIB1099), so go through the source-gen-aware marshaller — same as the render target.
        return (IntPtr)ComInterfaceMarshaller<ID2D1PathGeometry>.ConvertToUnmanaged(geom);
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
        var entry = _clipStack.Pop();
        switch (entry.Kind)
        {
            case ClipKind.AxisAligned:
                _rt.PopAxisAlignedClip();
                break;
            case ClipKind.GeometryLayer:
                _rt.PopLayer();
                if (entry.GeomPtr != IntPtr.Zero)
                    Marshal.Release(entry.GeomPtr);
                break;
            case ClipKind.OpacityLayer:
                _rt.PopLayer();
                break;
        }
    }

    // ── Opacity layers ──

    private static readonly D2D1_RECT_F Unbounded = new(
        float.NegativeInfinity,
        float.NegativeInfinity,
        float.PositiveInfinity,
        float.PositiveInfinity
    );

    private void RawPushOpacityLayer(float opacity, D2D1_RECT_F bounds)
    {
        var layerParams = new D2D1_LAYER_PARAMETERS
        {
            ContentBounds = bounds,
            GeometricMask = IntPtr.Zero,
            MaskAntialiasMode = D2D1_ANTIALIAS_MODE.PerPrimitive,
            MaskTransform = D2D1_MATRIX_3X2_F.Identity,
            Opacity = opacity,
            OpacityBrush = IntPtr.Zero,
            LayerOptions = D2D1_LAYER_OPTIONS.None,
        };
        _rt.PushLayer(in layerParams, null);
    }

    public void PushOpacity(float opacity) => PushOpacity(opacity, Unbounded);

    // The bounds are in the current transform's coordinates; what is drawn outside them can be lost.
    private void PushOpacity(float opacity, D2D1_RECT_F bounds)
    {
        RawPushOpacityLayer(opacity, bounds);
        _clipStack.Push(new ClipEntry(ClipKind.OpacityLayer, IntPtr.Zero, bounds, opacity, _currentTransform));
    }

    // Pop every active clip/layer (recording them) so CopyFromRenderTarget can run,
    // then restore via ResumeClips. The backdrop blur is the only caller.
    private List<ClipEntry> SuspendClips()
    {
        var saved = new List<ClipEntry>(_clipStack.Count);
        while (_clipStack.Count > 0)
        {
            var e = _clipStack.Pop();
            saved.Add(e); // topmost first
            if (e.Kind == ClipKind.AxisAligned)
                _rt.PopAxisAlignedClip();
            else
                _rt.PopLayer();
        }
        return saved;
    }

    private void ResumeClips(List<ClipEntry> saved)
    {
        // Re-push bottom-up so the original stack order is restored exactly.
        for (int i = saved.Count - 1; i >= 0; i--)
        {
            var e = saved[i];
            _rt.SetTransform(in e.Transform);
            switch (e.Kind)
            {
                case ClipKind.AxisAligned:
                    _rt.PushAxisAlignedClip(in e.Rect, e.AntialiasMode);
                    _clipStack.Push(e);
                    break;
                case ClipKind.GeometryLayer:
                    if (TryPushLayerWithMask(e.GeomPtr))
                        _clipStack.Push(e);
                    else if (e.GeomPtr != IntPtr.Zero)
                        Marshal.Release(e.GeomPtr); // dropped entry — nothing will pop/release it later
                    break;
                case ClipKind.OpacityLayer:
                    RawPushOpacityLayer(e.Opacity, e.Rect);
                    _clipStack.Push(e);
                    break;
            }
        }
        _rt.SetTransform(in _currentTransform);
    }

    public void PopOpacity()
    {
        if (_clipStack.Count > 0 && _clipStack.Peek().Kind == ClipKind.OpacityLayer)
        {
            _clipStack.Pop();
            _rt.PopLayer();
        }
    }

    // ── Backdrop blur ──

    // True Gaussian blur via the built-in CLSID_D2D1GaussianBlur effect — identical
    // to CSS backdrop-filter: blur(). Needs ID2D1DeviceContext. Returns false on any
    // failure so the caller falls back to the dual-filter pyramid.
    // ID2D1DeviceContext vtable: CreateEffect=63, DrawImage=83.
    // ID2D1Effect vtable: SetValue=9, SetInput=14, GetOutput=18.
    private unsafe bool TryGaussianBlur(
        IntPtr snapshot,
        float x,
        float y,
        float w,
        float h,
        CornerRadius radius,
        float blurRadius
    )
    {
        IntPtr dc = _deviceContext!.Handle;
        if (dc == IntPtr.Zero)
            return false;
        IntPtr effect = IntPtr.Zero;
        IntPtr output = IntPtr.Zero;
        bool clip = false;
        try
        {
            IntPtr* dcVtbl = *(IntPtr**)dc;
            var createEffect = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)dcVtbl[63];
            var clsid = D2DDeviceContextHelper.CLSID_D2D1GaussianBlur;
            int hr = createEffect(dc, &clsid, &effect);
            if (hr < 0 || effect == IntPtr.Zero)
                return false;

            IntPtr* effVtbl = *(IntPtr**)effect;
            var setValue = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, void*, uint, int>)effVtbl[9];
            var setInput = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int, void>)effVtbl[14];
            var getOutput = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)effVtbl[18];

            setInput(effect, 0, snapshot, 1);
            float sigma = MathF.Max(blurRadius, 0.5f);
            // PROP 0 = STANDARD_DEVIATION (FLOAT=5); PROP 2 = BORDER_MODE (ENUM=11),
            // HARD(1) clamps edge pixels so the blur doesn't fade to transparent
            // at the region edges (matches CSS backdrop-filter edge handling).
            setValue(effect, 0, 5, &sigma, sizeof(float));
            uint borderHard = 1;
            setValue(effect, 2, 11, &borderHard, sizeof(uint));
            getOutput(effect, &output);
            if (output == IntPtr.Zero)
                return false;

            SetClipRoundedRect(x, y, w, h, radius);
            clip = true;
            var drawImage = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D2D1_POINT_2F*, D2D1_RECT_F*, int, int, void>)
                dcVtbl[83];
            var offset = new D2D1_POINT_2F(x, y);
            drawImage(
                dc,
                output,
                &offset,
                null,
                1 /* linear */
                ,
                0 /* source-over */
            );
            ResetClip();
            clip = false;
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (clip)
                ResetClip();
            if (output != IntPtr.Zero)
                Marshal.Release(output);
            if (effect != IntPtr.Zero)
                Marshal.Release(effect);
        }
    }

    // Halve a bitmap into a fresh compatible render target with bilinear filtering.
    private unsafe bool DownsampleStep(
        IntPtr src,
        uint srcW,
        uint srcH,
        uint dstW,
        uint dstH,
        out ID2D1BitmapRenderTarget? rt,
        out IntPtr bmp
    )
    {
        rt = null;
        bmp = IntPtr.Zero;
        // Equal DIP and pixel sizes pin the level at 96 DPI. Given only a pixel size the target would inherit
        // the parent's DPI, and the pixel-valued rectangles below would no longer match the bitmap.
        var size = new D2D1_SIZE_U(dstW, dstH);
        var dipSize = new D2D1_SIZE_F { Width = dstW, Height = dstH };
        if (_rt.CreateCompatibleRenderTarget((IntPtr)(&dipSize), (IntPtr)(&size), IntPtr.Zero, 0, out var crt) < 0 || crt is null)
            return false;
        var s = new D2D1_RECT_F(0, 0, srcW, srcH);
        var d = new D2D1_RECT_F(0, 0, dstW, dstH);
        crt.BeginDraw();
        crt.Clear(IntPtr.Zero);
        crt.DrawBitmap(
            src,
            (IntPtr)(&d),
            1f,
            1 /* linear */
            ,
            (IntPtr)(&s)
        );
        crt.EndDraw(out _, out _);
        if (crt.GetBitmap(out bmp) < 0 || bmp == IntPtr.Zero)
        {
            (crt as IDisposable)?.Dispose();
            return false;
        }
        rt = crt;
        return true;
    }

    // Re-render a smaller bitmap into an existing (larger) render target with
    // bilinear filtering. The target's own bitmap pointer (already held by the
    // caller) reflects the new content after EndDraw — no extra GetBitmap ref.
    private static unsafe bool UpsampleStep(ID2D1BitmapRenderTarget rt, IntPtr src, uint srcW, uint srcH, uint dstW, uint dstH)
    {
        var s = new D2D1_RECT_F(0, 0, srcW, srcH);
        var d = new D2D1_RECT_F(0, 0, dstW, dstH);
        rt.BeginDraw();
        rt.Clear(IntPtr.Zero);
        rt.DrawBitmap(
            src,
            (IntPtr)(&d),
            1f,
            1 /* linear */
            ,
            (IntPtr)(&s)
        );
        return rt.EndDraw(out _, out _) >= 0;
    }

    /// <summary>Test hook: "gaussian" or "fallback" for the last backdrop blur this context drew.</summary>
    internal string? LastBackdropBlurPathForTests { get; private set; }

    // Real backdrop blur. Snapshot the already-rendered region into an offscreen
    // bitmap (ID2D1Bitmap::CopyFromRenderTarget), then composite a few slightly
    // offset copies back at incremental-average opacity — a 3x3 box blur — clipped
    // to the rounded rect, with a dimming tint on top. Uses only base
    // ID2D1RenderTarget / ID2D1Bitmap methods, so it renders identically on the
    // GPU HwndRenderTarget and the software DC target the capture harness uses.
    // CopyFromRenderTarget is dispatched through the vtable (slot 9) because the
    // typed ID2D1Bitmap interface isn't declared; every COM failure (or any
    // exception) falls back to the flat tint, so a dialog never fails to paint.
    public int BackdropBlurCount { get; private set; }

    public unsafe void FillRoundedRectBackdropBlur(
        float x,
        float y,
        float w,
        float h,
        CornerRadius radius,
        float blurRadius,
        Color tint
    )
    {
        BackdropBlurCount++;
        if (w <= 0 || h <= 0)
            return;

        IntPtr bmpPtr = IntPtr.Zero;
        IntPtr rtPtr = IntPtr.Zero;
        bool clipped = false;
        var pyramid = new List<(ID2D1BitmapRenderTarget Rt, IntPtr Bmp, uint W, uint H)>();
        try
        {
            // Map the region's corners to absolute device pixels.
            var (wx0, wy0) = TransformPoint(x, y);
            var (wx1, wy1) = TransformPoint(x + w, y + h);
            _rt.GetDpi(out float dpiX, out float dpiY);
            float scaleX = dpiX / 96f,
                scaleY = dpiY / 96f;
            var px = _rt.GetPixelSize();

            int left = Math.Clamp((int)MathF.Floor(MathF.Min(wx0, wx1) * scaleX), 0, (int)px.Width);
            int top = Math.Clamp((int)MathF.Floor(MathF.Min(wy0, wy1) * scaleY), 0, (int)px.Height);
            int right = Math.Clamp((int)MathF.Ceiling(MathF.Max(wx0, wx1) * scaleX), 0, (int)px.Width);
            int bottom = Math.Clamp((int)MathF.Ceiling(MathF.Max(wy0, wy1) * scaleY), 0, (int)px.Height);
            uint pw = (uint)Math.Max(right - left, 0);
            uint ph = (uint)Math.Max(bottom - top, 0);
            if (pw == 0 || ph == 0)
            {
                FillRoundedRect(x, y, w, h, radius.TopLeft, tint);
                return;
            }

            // Snapshot bitmap matching the RT's pixel format, at 96 DPI so its DIP
            // extent equals its pixel extent (keeps the draw-back math 1:1).
            var props = new D2D1_BITMAP_PROPERTIES
            {
                PixelFormat = _rt.GetPixelFormat(),
                DpiX = 96f,
                DpiY = 96f,
            };
            int hr = _rt.CreateBitmap(new D2D1_SIZE_U(pw, ph), IntPtr.Zero, 0, (IntPtr)(&props), out bmpPtr);
            if (hr < 0 || bmpPtr == IntPtr.Zero)
            {
                FillRoundedRect(x, y, w, h, radius.TopLeft, tint);
                return;
            }

            rtPtr = (IntPtr)ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged(_rt);
            if (rtPtr == IntPtr.Zero)
            {
                FillRoundedRect(x, y, w, h, radius.TopLeft, tint);
                return;
            }
            var dst = new D2D1_POINT_2U(0, 0);
            var srcU = new D2D1_RECT_U((uint)left, (uint)top, (uint)right, (uint)bottom);
            // ID2D1Bitmap vtable: 0..2 IUnknown, 3 GetFactory, 4 GetSize,
            // 5 GetPixelSize, 6 GetPixelFormat, 7 GetDpi, 8 CopyFromBitmap,
            // 9 CopyFromRenderTarget.
            IntPtr* vtbl = *(IntPtr**)bmpPtr;
            var copyFromRt = (delegate* unmanaged[Stdcall]<IntPtr, D2D1_POINT_2U*, IntPtr, D2D1_RECT_U*, int>)vtbl[9];
            // CopyFromRenderTarget fails (D2DERR_RENDER_TARGET_HAS_LAYER_OR_CLIPRECT)
            // if any clip/layer is active, so suspend the whole clip stack for the
            // copy and restore it immediately after.
            int copyHr;
            var savedClips = SuspendClips();
            try
            {
                _rt.Flush(out _, out _);
                copyHr = copyFromRt(bmpPtr, &dst, rtPtr, &srcU);
            }
            finally
            {
                ResumeClips(savedClips);
            }
            if (copyHr < 0)
            {
                FillRoundedRect(x, y, w, h, radius.TopLeft, tint);
                return;
            }

            // Preferred path: the true Direct2D Gaussian-blur effect (identical to
            // CSS backdrop-filter: blur). Available whenever the render target
            // exposes ID2D1DeviceContext (Windows 8+). Falls through to the
            // dual-filter pyramid below on older systems / software rasterizers.
            if (_deviceContext is { IsAvailable: true } && TryGaussianBlur(bmpPtr, x, y, w, h, radius, blurRadius))
            {
                LastBackdropBlurPathForTests = "gaussian";
                FillRoundedRect(x, y, w, h, radius.TopLeft, tint);
                return;
            }

            // Fallback dual-filter blur: build a downsample pyramid (progressive bilinear
            // halving — each step box-averages 2x2), then progressively bilinear-
            // UPSAMPLE back up the chain a step at a time before the final draw to
            // the region. Progressive up/down sampling approximates a Gaussian far
            // better than a single big upscale (which leaves visible linear facets),
            // giving the smooth frosted-glass look of CSS backdrop-filter: blur().
            LastBackdropBlurPathForTests = "fallback";
            int levels = (int)Math.Clamp(MathF.Log2(MathF.Max(blurRadius, 2f)) + 1f, 2f, 6f);
            IntPtr srcBmp = bmpPtr;
            uint cw = pw,
                ch = ph;
            for (int lvl = 0; lvl < levels; lvl++)
            {
                uint nw = Math.Max(1u, cw / 2);
                uint nh = Math.Max(1u, ch / 2);
                if (nw < 2 || nh < 2)
                    break;
                if (!DownsampleStep(srcBmp, cw, ch, nw, nh, out var crt, out var levelBmp) || crt is null)
                    break;
                pyramid.Add((crt, levelBmp, nw, nh));
                srcBmp = levelBmp;
                cw = nw;
                ch = nh;
            }

            // Progressive upsample: walk back up the pyramid, doubling each step by
            // re-rendering the smaller level into the next-larger level's render
            // target. Each bilinear 2x upscale smooths the previous result.
            for (int i = pyramid.Count - 2; i >= 0; i--)
            {
                var (rt, bmp, lw, lh) = pyramid[i];
                if (!UpsampleStep(rt, srcBmp, cw, ch, lw, lh))
                    break;
                srcBmp = bmp; // same pointer, content refreshed by the re-render
                cw = lw;
                ch = lh;
            }

            // Final bilinear upscale of the smoothed result over the region,
            // clipped to the rounded rect.
            SetClipRoundedRect(x, y, w, h, radius);
            clipped = true;
            var blurSrc = new D2D1_RECT_F(0, 0, cw, ch);
            var blurDst = new D2D1_RECT_F(x, y, x + w, y + h);
            _rt.DrawBitmap(
                srcBmp,
                (IntPtr)(&blurDst),
                1f,
                1 /* linear */
                ,
                (IntPtr)(&blurSrc)
            );
            ResetClip();
            clipped = false;

            // Dimming scrim over the blurred backdrop.
            FillRoundedRect(x, y, w, h, radius.TopLeft, tint);
        }
        catch
        {
            FillRoundedRect(x, y, w, h, radius.TopLeft, tint);
        }
        finally
        {
            if (clipped)
                ResetClip();
            foreach (var (rt, bmp, _, _) in pyramid)
            {
                if (bmp != IntPtr.Zero)
                    Marshal.Release(bmp);
                (rt as IDisposable)?.Dispose();
            }
            if (rtPtr != IntPtr.Zero)
                ComInterfaceMarshaller<ID2D1RenderTarget>.Free((void*)rtPtr);
            if (bmpPtr != IntPtr.Zero)
                Marshal.Release(bmpPtr);
        }
    }

    // ── Images ──

    // Uploaded pixel buffers and their D2D bitmaps, least recently drawn first, keyed by the array's
    // REFERENCE. The index is a ConditionalWeakTable and entries hold the array weakly, so the cache
    // never keeps pixels alive after their owner drops them; BeginFrame sweeps those entries. Bounded
    // by bytes, not count: a screen of thumbnails is many small buffers, a decoded image one large one.
    // The bitmaps belong to _rt, so Dispose releases them with the brush and stroke caches, and device
    // loss disposes this context.
    private sealed class ImageCacheEntry(WeakReference<byte[]> pixels, int width, int height, IntPtr bitmap)
    {
        public readonly WeakReference<byte[]> Pixels = pixels;
        public readonly int Width = width;
        public readonly int Height = height;
        public readonly IntPtr Bitmap = bitmap;

        public long Bytes => (long)Width * Height * 4;
    }

    internal const long DefaultImageCacheBudgetBytes = 64L * 1024 * 1024;

    private readonly LinkedList<ImageCacheEntry> _imageLru = new();
    private readonly ConditionalWeakTable<byte[], LinkedListNode<ImageCacheEntry>> _imageIndex = new();
    private long _imageCacheBytes;
    private long _imageCacheBudget = DefaultImageCacheBudgetBytes;

    internal long ImageCacheBytesForTest => _imageCacheBytes;

    internal int ImageCacheCountForTest => _imageLru.Count;

    internal long ImageCacheBudgetForTest
    {
        get => _imageCacheBudget;
        set => _imageCacheBudget = value;
    }

    internal int ImageUploadsForTest { get; private set; }

    /// <summary>Pixel bytes handed to <see cref="DrawImageData(byte[], int, int, float, float, float, float, float)"/> since the last <see cref="BeginFrame"/>.</summary>
    internal long ImageBytesDrawnThisFrame { get; private set; }

    /// <summary>
    /// Blit premultiplied BGRA8 pixels into the destination rect (the current transform applies), linearly
    /// filtered. Bitmaps are cached against <paramref name="bgraPremultiplied"/>'s REFERENCE (least recently
    /// drawn evicted past a byte budget), so callers must hand over a new array, or call
    /// <see cref="RefreshImageData"/>, to show new pixels.
    /// </summary>
    public void DrawImageData(
        byte[] bgraPremultiplied,
        int width,
        int height,
        float dx,
        float dy,
        float dw,
        float dh,
        float opacity = 1f
    ) => DrawImageDataCore(bgraPremultiplied, width, height, dx, dy, dw, dh, 1, opacity);

    public void DrawImageData(
        byte[] bgraPremultiplied,
        int width,
        int height,
        float dx,
        float dy,
        float dw,
        float dh,
        BitmapInterpolation interpolation,
        float opacity = 1f
    ) =>
        DrawImageDataCore(
            bgraPremultiplied,
            width,
            height,
            dx,
            dy,
            dw,
            dh,
            interpolation == BitmapInterpolation.NearestNeighbor ? 0 : 1,
            opacity
        );

    /// <summary>Region copies <see cref="RefreshImageData"/> made into a cached bitmap.</summary>
    internal int ImageRegionRefreshesForTest { get; private set; }

    public void RefreshImageData(byte[] bgraPremultiplied, int width, int height, int x, int y, int regionWidth, int regionHeight)
    {
        if (_outer is not null)
        {
            _outer.RefreshImageData(bgraPremultiplied, width, height, x, y, regionWidth, regionHeight);
            return;
        }
        // Subtracted rather than added: x + regionWidth can overflow to a negative that passes the bound.
        if (regionWidth <= 0 || regionHeight <= 0 || x < 0 || y < 0 || regionWidth > width - x || regionHeight > height - y)
            return;
        if (bgraPremultiplied.Length < (long)width * height * 4)
            return;
        // A miss needs nothing: the next DrawImageData uploads the whole array, new pixels included.
        if (!_imageIndex.TryGetValue(bgraPremultiplied, out var node) || node.Value.Width != width || node.Value.Height != height)
            return;
        try
        {
            int stride = width * 4;
            var rect = new D2D1_RECT_U((uint)x, (uint)y, (uint)(x + regionWidth), (uint)(y + regionHeight));
            int hr = D2D1Interfaces.Bitmap_CopyFromMemory(
                node.Value.Bitmap,
                rect,
                bgraPremultiplied.AsSpan(y * stride + x * 4),
                (uint)stride
            );
            if (hr >= 0)
                ImageRegionRefreshesForTest++;
        }
        catch
        {
            // Same contract as a draw: paint must never throw.
        }
    }

    private unsafe void DrawImageDataCore(
        byte[] bgraPremultiplied,
        int width,
        int height,
        float dx,
        float dy,
        float dw,
        float dh,
        int mode,
        float opacity
    )
    {
        if (width <= 0 || height <= 0)
            return;
        if (bgraPremultiplied.Length < (long)width * height * 4)
            return;

        ImageBytesDrawnThisFrame += (long)width * height * 4;

        try
        {
            IntPtr bmpPtr = GetOrUploadBitmap(bgraPremultiplied, width, height);
            if (bmpPtr == IntPtr.Zero)
                return;

            var dst = new D2D1_RECT_F(dx, dy, dx + dw, dy + dh);
            _rt.DrawBitmap(bmpPtr, (IntPtr)(&dst), Math.Clamp(opacity, 0f, 1f), mode, IntPtr.Zero);
        }
        catch
        {
            // A paint must never throw.
        }
    }

    /// <summary>
    /// The cached bitmap for <paramref name="pixels"/>, uploading it first on a miss. The returned
    /// pointer stays owned by the cache — callers must not release it.
    /// </summary>
    private unsafe IntPtr GetOrUploadBitmap(byte[] pixels, int width, int height)
    {
        if (_outer is not null)
            return _outer.GetOrUploadBitmap(pixels, width, height);
        if (_imageIndex.TryGetValue(pixels, out var node))
        {
            if (node.Value.Width == width && node.Value.Height == height)
            {
                _imageLru.Remove(node);
                _imageLru.AddLast(node);
                return node.Value.Bitmap;
            }
            RemoveImageEntry(node, pixels);
        }

        var props = new D2D1_BITMAP_PROPERTIES
        {
            PixelFormat = new D2D1_PIXEL_FORMAT
            {
                Format = 87, // DXGI_FORMAT_B8G8R8A8_UNORM
                AlphaMode = D2D1_ALPHA_MODE.Premultiplied,
            },
            DpiX = 96f,
            DpiY = 96f,
        };

        IntPtr bmpPtr;
        fixed (byte* src = pixels)
        {
            int hr = _rt.CreateBitmap(
                new D2D1_SIZE_U((uint)width, (uint)height),
                (IntPtr)src,
                (uint)(width * 4),
                (IntPtr)(&props),
                out bmpPtr
            );
            if (hr < 0 || bmpPtr == IntPtr.Zero)
                return IntPtr.Zero;
        }

        var added = _imageLru.AddLast(new ImageCacheEntry(new WeakReference<byte[]>(pixels), width, height, bmpPtr));
        _imageIndex.AddOrUpdate(pixels, added);
        _imageCacheBytes += added.Value.Bytes;
        ImageUploadsForTest++;
        EvictImagesOverBudget(added);
        return bmpPtr;
    }

    // Mid-frame release is safe: the single-entry cache this replaced released a drawn bitmap on
    // every miss. The entry just added is never evicted, so one image larger than the budget still
    // draws (and is the only thing cached).
    private void EvictImagesOverBudget(LinkedListNode<ImageCacheEntry> keep)
    {
        while (_imageCacheBytes > _imageCacheBudget && _imageLru.First is { } oldest && oldest != keep)
        {
            oldest.Value.Pixels.TryGetTarget(out var key);
            RemoveImageEntry(oldest, key);
        }
    }

    private void RemoveImageEntry(LinkedListNode<ImageCacheEntry> node, byte[]? key)
    {
        _imageLru.Remove(node);
        _imageCacheBytes -= node.Value.Bytes;
        Marshal.Release(node.Value.Bitmap);
        if (key is not null)
            _imageIndex.Remove(key);
    }

    private void SweepDeadImages()
    {
        var node = _imageLru.First;
        while (node is not null)
        {
            var next = node.Next;
            if (!node.Value.Pixels.TryGetTarget(out _))
                RemoveImageEntry(node, null);
            node = next;
        }
    }

    private void ReleaseImageCache()
    {
        while (_imageLru.First is { } node)
        {
            node.Value.Pixels.TryGetTarget(out var key);
            RemoveImageEntry(node, key);
        }
    }

    // ── Retained bitmaps (FX-01) ──

    /// <summary>
    /// Create a retained GPU bitmap valid across frames (FX-01 part 1). Requires an owning
    /// <see cref="D2DRenderTargetManager"/> — passed at construction — since that is where the
    /// live-bitmap registry and device-generation counter live (device-loss recreation lands in a
    /// later FX-01 part). Allocation itself happens against this context's own render target rather
    /// than the manager's HWND-bound <see cref="D2DRenderTargetManager.RenderTarget"/> property, so the
    /// call works identically whether this context wraps a live window surface or the HWND-free
    /// software DC target the offscreen test/screenshot harnesses use.
    /// </summary>
    public RetainedBitmap CreateRetainedBitmap(int width, int height)
    {
        // Matches the codebase's established cross-thread guard idiom (Binding.cs et al.): only
        // enforce while a message loop is actually pumping, so headless/offscreen test harnesses
        // (no MessageLoop.Run() ever called) are unaffected.
        if (Core.MessageLoop.IsRunning && !Core.MessageLoop.CheckAccess())
            throw new InvalidOperationException("CreateRetainedBitmap must be called from the UI thread.");
        if (_renderTargetManager is null)
            throw new NotSupportedException("This drawing context has no owning D2DRenderTargetManager.");
        return _renderTargetManager.CreateRetainedBitmap(_rt, width, height);
    }

    /// <summary>
    /// Whether this context may draw <paramref name="bitmap"/> (FX-01). Ownership is the allocating
    /// <see cref="D2DRenderTargetManager"/>, not the render target — device-loss recovery re-allocates
    /// every live bitmap against a fresh target while keeping the manager, so keying on the target would
    /// make every bitmap foreign to its own owner right after a GPU reset. A context with no manager (the
    /// offscreen capture path: <c>ControlRasterizer</c>, <c>Window</c>'s DC render target) can never draw
    /// a retained bitmap, which is exactly the cross-device case this guard exists to stop.
    /// </summary>
    public bool CanDrawRetainedBitmap(RetainedBitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        return _renderTargetManager is not null && ReferenceEquals(bitmap.Owner, _renderTargetManager);
    }

    /// <summary>
    /// Draws a raw native <c>ID2D1Bitmap</c> onto this context's render target at (0,0), stretched to
    /// <paramref name="width"/>×<paramref name="height"/>, with nearest-neighbor sampling for
    /// pixel-exact read-back. Test-only hook (FX-01 part 2): lets D2DOffscreenHarness-based tests read
    /// back a <see cref="RetainedBitmap"/>'s content after <see cref="RetainedBitmap.CopyFromMemory"/>,
    /// ahead of Task 11's public bitmap-composition API.
    /// </summary>
    internal unsafe void DrawRawBitmapForReadback(IntPtr nativeBitmap, int width, int height)
    {
        var dst = new D2D1_RECT_F(0, 0, width, height);
        _rt.DrawBitmap(
            nativeBitmap,
            (IntPtr)(&dst),
            1f,
            0 /* nearest neighbor — exact pixel read-back for tests */
            ,
            IntPtr.Zero
        );
    }

    /// <summary>
    /// Blit a region of a <see cref="RetainedBitmap"/> into a destination rectangle via
    /// <c>ID2D1RenderTarget::DrawBitmap</c> (FX-01 part 3). Honors the ambient transform: the render
    /// target's current transform — already pushed via <c>SetTransform</c>/the Translate/Scale/Rotate
    /// ops — is exactly what <c>DrawBitmap</c> composes destination coordinates against, so no
    /// special-casing is needed here. The native bitmap is BORROWED — owned and released by
    /// <see cref="RetainedBitmap.Dispose"/>, never released here.
    /// </summary>
    public unsafe void DrawRetainedBitmap(
        RetainedBitmap bitmap,
        float dx,
        float dy,
        float dw,
        float dh,
        float sx,
        float sy,
        float sw,
        float sh,
        BitmapInterpolation interpolation,
        float opacity = 1f
    )
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        if (Core.MessageLoop.IsRunning && !Core.MessageLoop.CheckAccess())
            throw new InvalidOperationException("DrawRetainedBitmap must be called from the UI thread.");
        if (!CanDrawRetainedBitmap(bitmap))
            return;
        if (dw <= 0 || dh <= 0 || sw <= 0 || sh <= 0)
            return;
        if (sx < 0 || sy < 0 || sx + sw > bitmap.Width || sy + sh > bitmap.Height)
            throw new ArgumentOutOfRangeException(nameof(sx), "Source rect exceeds bitmap bounds.");

        var dst = new D2D1_RECT_F(dx, dy, dx + dw, dy + dh);
        var src = new D2D1_RECT_F(sx, sy, sx + sw, sy + sh);
        int mode = interpolation == BitmapInterpolation.NearestNeighbor ? 0 : 1; // D2D1_BITMAP_INTERPOLATION_MODE
        _rt.DrawBitmap(bitmap.NativeBitmap, (IntPtr)(&dst), Math.Clamp(opacity, 0f, 1f), mode, (IntPtr)(&src));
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
        if (dx == 0 && dy == 0)
            return;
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

    public void MultiplyTransform(System.Numerics.Matrix3x2 transform)
    {
        var local = new D2D1_MATRIX_3X2_F
        {
            M11 = transform.M11,
            M12 = transform.M12,
            M21 = transform.M21,
            M22 = transform.M22,
            M31 = transform.M31,
            M32 = transform.M32,
        };
        _currentTransform = D2D1_MATRIX_3X2_F.Multiply(local, _currentTransform);
        _rt.SetTransform(in _currentTransform);
    }

    public float PixelScale
    {
        get
        {
            _rt.GetDpi(out float dpiX, out _);
            return dpiX / 96f;
        }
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

        ReleaseAll(_gradientBrushCache);
        ReleaseAll(_gradientBrushCachePrev);
        ReleaseAll(_gradientStopsCache);
        ReleaseAll(_gradientStopsCachePrev);
        ReleaseAll(_checkerBrushCache);
        ReleaseAll(_checkerBrushCachePrev);

        // Layouts hold their format, so they go out first.
        _textLayoutCache.Clear();
        Array.Clear(_recentText);
        _seenText.Clear();
        _nextText = 0;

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

        _textShadows.Clear();
        _textShadowsFail = false;
    }

    public void Dispose()
    {
        ReleaseColorGlyphContext();
        ClearBrushCache();
        ReleaseImageCache();
        _effects?.Dispose();
        _effects = null;

        foreach (var style in _strokeStyleCache.Values)
        {
            var s = style;
            ComHelper.Release(ref s);
        }
        _strokeStyleCache.Clear();

        _dashStrokeStyleCache.Clear();
        _roundedMasks.Clear();
        _shapePaths.Clear();

        // Release any held geometry pointers
        foreach (var entry in _clipStack)
        {
            if (entry.GeomPtr != IntPtr.Zero)
                Marshal.Release(entry.GeomPtr);
        }
        _clipStack.Clear();

        // Don't dispose the render target -- D2DRenderTargetManager owns it
    }
}
