namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Layout.Text;

internal sealed partial class Direct2DDrawingContext : IShapedTextContext
{
    // DWRITE_RENDERING_MODE_OUTLINE and DWRITE_PIXEL_GEOMETRY_FLAT.
    private const int RenderingModeOutline = 6;
    private const int PixelGeometryFlat = 0;

    // One for the process, like the factories: created on first use and never released.
    private static IntPtr s_outlineParams;
    private static bool s_outlineParamsChecked;
    private static readonly Lock OutlineParamsLock = new();

    private IntPtr _colorGlyphContext;
    private bool _colorGlyphContextChecked;

    public void DrawOutlined(ShapedText text, float x, float baseline, Color foreground)
    {
        ArgumentNullException.ThrowIfNull(text);
        ObjectDisposedException.ThrowIf(text.IsDisposed, text);
        if (!float.IsFinite(x) || !float.IsFinite(baseline))
            throw new ArgumentOutOfRangeException(nameof(x));
        if (foreground.A == 0)
            return;
        float lift = ShapedText.EdgeLift(foreground);
        bool grouped = text.IsGrouped(foreground);
        if (grouped)
        {
            (float left, float top, float right, float bottom) = text.Ink;
            PushOpacity(foreground.A / 255f, new D2D1_RECT_F(x + left, baseline + top, x + right, baseline + bottom));
            foreground = foreground with { A = 255 };
        }
        try
        {
            DrawOutlines(text, x, baseline, foreground, skipColorGlyphs: false);
            if (lift > 0)
                DrawOutlines(text, x, baseline, foreground with { A = (byte)MathF.Round(lift * 255) }, skipColorGlyphs: true);
        }
        finally
        {
            if (grouped)
                PopOpacity();
        }
    }

    private void DrawOutlines(ShapedText text, float x, float baseline, Color foreground, bool skipColorGlyphs)
    {
        if (text.Regular is { } regular)
            DrawEmboldened(text, regular, x, baseline, foreground);
        IntPtr outline = OutlineParams();
        if (outline == IntPtr.Zero)
        {
            DrawRuns(text, x, baseline, foreground, skipColorGlyphs, skipStroked: true);
            return;
        }
        _rt.GetTextRenderingParams(out IntPtr previous);
        _rt.SetTextRenderingParams(outline);
        try
        {
            DrawRuns(text, x, baseline, foreground, skipColorGlyphs, skipStroked: true);
        }
        finally
        {
            _rt.SetTextRenderingParams(previous);
            if (previous != IntPtr.Zero)
                Marshal.Release(previous);
        }
    }

    // Browsers embolden a family without a bold face by stroking the regular outlines, not with DirectWrite's simulation.
    // Only the characters DirectWrite emboldened: the runs in a real bold face are drawn by DrawRuns.
    private void DrawEmboldened(ShapedText emboldened, ShapedText text, float x, float baseline, Color foreground)
    {
        var brush = GetBrush(foreground);
        try
        {
            GlyphDrawBatch[] batches = emboldened.RegularBatches;
            for (int i = 0; i < batches.Length; i++)
            {
                var placement = text.Placements[batches[i].PlacementIndex];
                if (placement.IsHidden || !emboldened.StrokesAt(placement.TextStart))
                    continue;
                var run = text.Runs[placement.RunIndex];
                var geometry = run.Outlines.Of(i, batches[i], placement, run);
                var local = new D2D1_MATRIX_3X2_F
                {
                    M11 = placement.ScaleX,
                    M22 = 1,
                    M31 = x + placement.DestinationX + (placement.BaselineX - placement.NaturalLeft) * placement.ScaleX,
                    M32 = baseline - text.Ascent + run.Y,
                };
                var transform = D2D1_MATRIX_3X2_F.Multiply(local, _currentTransform);
                _rt.SetTransform(in transform);
                _rt.FillGeometry(geometry, brush, null);
                _rt.DrawGeometry(geometry, brush, ShapedText.SyntheticBoldWidth(run.EmSize), null);
            }
        }
        finally
        {
            _rt.SetTransform(in _currentTransform);
        }
    }

    private static IntPtr OutlineParams()
    {
        lock (OutlineParamsLock)
        {
            if (!s_outlineParamsChecked)
            {
                s_outlineParamsChecked = true;
                int hr = D2DFactoryManager.DWriteFactory.CreateCustomRenderingParams(
                    1f,
                    0f,
                    0f,
                    PixelGeometryFlat,
                    RenderingModeOutline,
                    out s_outlineParams
                );
                if (hr < 0)
                    s_outlineParams = IntPtr.Zero;
            }
            return s_outlineParams;
        }
    }

    public ShapedText Shape(string text, string fontFamily, float emSize, int fontStyle, ReadOnlySpan<TextCluster> clusters) =>
        DirectWriteShaper.Shape(text, fontFamily, emSize, fontStyle, clusters);

    ShapedText IShapedTextContext.Shape(
        string text,
        string fontFamily,
        float emSize,
        int fontStyle,
        ReadOnlySpan<TextCluster> clusters,
        TextRunContext? context
    ) => DirectWriteShaper.Shape(text, fontFamily, emSize, fontStyle, clusters, context);

    public void Draw(ShapedText text, float x, float baseline, Color foreground)
    {
        ArgumentNullException.ThrowIfNull(text);
        ObjectDisposedException.ThrowIf(text.IsDisposed, text);
        if (!float.IsFinite(x) || !float.IsFinite(baseline))
            throw new ArgumentOutOfRangeException(nameof(x));
        DrawRuns(text, x, baseline, foreground, skipColorGlyphs: false, skipStroked: false);
    }

    private unsafe void DrawRuns(
        ShapedText text,
        float x,
        float baseline,
        Color foreground,
        bool skipColorGlyphs,
        bool skipStroked
    )
    {
        EnsureColorGlyphContext();
        var brush = GetBrush(foreground);
        void* brushPointer = ComInterfaceMarshaller<ID2D1SolidColorBrush>.ConvertToUnmanaged(brush);
        try
        {
            foreach (var batch in text.DrawBatches)
            {
                var placement = text.Placements[batch.PlacementIndex];
                if (placement.IsHidden)
                    continue;
                var run = text.Runs[placement.RunIndex];
                if (skipColorGlyphs && run.HasColorGlyphs || skipStroked && run.IsStroked)
                    continue;
                var local = new D2D1_MATRIX_3X2_F
                {
                    M11 = placement.ScaleX,
                    M22 = 1,
                    M31 = x + placement.DestinationX - placement.NaturalLeft * placement.ScaleX,
                    M32 = baseline - text.Ascent,
                };
                var transform = D2D1_MATRIX_3X2_F.Multiply(local, _currentTransform);
                _rt.SetTransform(in transform);
                fixed (ushort* indices = run.Indices)
                fixed (float* advances = batch.Advances ?? run.Advances)
                fixed (DWRITE_GLYPH_OFFSET* offsets = run.Offsets)
                {
                    var glyphs = new DWRITE_GLYPH_RUN
                    {
                        FontFace = run.FontFace,
                        FontEmSize = run.EmSize,
                        GlyphCount = (uint)batch.GlyphCount,
                        GlyphIndices = indices + placement.GlyphStart,
                        GlyphAdvances = advances + (batch.Advances is null ? placement.GlyphStart : 0),
                        GlyphOffsets = offsets + placement.GlyphStart,
                        BidiLevel = run.BidiLevel,
                    };
                    var origin = new D2D1_POINT_2F(placement.BaselineX, run.Y);
                    if (_colorGlyphContext != IntPtr.Zero && run.HasColorGlyphs)
                    {
                        // Windows SDK 10.0.26100 d2d1_3.h: IUnknown + Resource + RenderTarget + DeviceContext through DeviceContext7.
                        var table = *(void***)_colorGlyphContext;
                        var draw = (delegate* unmanaged[Stdcall]<
                            IntPtr,
                            D2D1_POINT_2F,
                            DWRITE_GLYPH_RUN*,
                            IntPtr,
                            void*,
                            IntPtr,
                            uint,
                            int,
                            int,
                            void>)
                            table[122];
                        draw(_colorGlyphContext, origin, &glyphs, IntPtr.Zero, brushPointer, IntPtr.Zero, 0, 0, 0);
                    }
                    else if (!run.HasColorGlyphs || !DrawColorLayers(&glyphs, origin, foreground))
                        _rt.DrawGlyphRun(origin, (IntPtr)(&glyphs), (IntPtr)brushPointer, 0);
                }
            }
        }
        finally
        {
            _rt.SetTransform(in _currentTransform);
            ComInterfaceMarshaller<ID2D1SolidColorBrush>.Free(brushPointer);
        }
    }

    // Draws a color run's layers one by one, for a target without ID2D1DeviceContext7. False, with nothing drawn, when the
    // glyphs have no layers.
    private unsafe bool DrawColorLayers(DWRITE_GLYPH_RUN* glyphs, D2D1_POINT_2F origin, Color foreground)
    {
        void* factory = ComInterfaceMarshaller<IDWriteFactory>.ConvertToUnmanaged(D2DFactoryManager.DWriteFactory);
        IntPtr factory2;
        try
        {
            var iid = new Guid("0439fc60-ca44-4994-8dee-3a9af7b732ec");
            if (Marshal.QueryInterface((IntPtr)factory, in iid, out factory2) < 0)
                return false;
        }
        finally
        {
            ComInterfaceMarshaller<IDWriteFactory>.Free(factory);
        }
        IntPtr layers = IntPtr.Zero;
        try
        {
            // dwrite.h, dwrite_1.h and dwrite_2.h: IUnknown (0-2), IDWriteFactory (3-23), IDWriteFactory1 (24-25), then
            // IDWriteFactory2's GetSystemFontFallback, CreateFontFallbackBuilder and TranslateColorGlyphRun (28).
            var translate = (delegate* unmanaged[Stdcall]<
                IntPtr,
                float,
                float,
                DWRITE_GLYPH_RUN*,
                IntPtr,
                int,
                IntPtr,
                uint,
                IntPtr*,
                int>)
                (*(void***)factory2)[28];
            if (translate(factory2, origin.X, origin.Y, glyphs, IntPtr.Zero, 0, IntPtr.Zero, 0, &layers) < 0)
                return false;
            // IDWriteColorGlyphRunEnumerator: MoveNext (3) and GetCurrentRun (4), whose layer lives until the next MoveNext.
            var table = *(void***)layers;
            var moveNext = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)table[3];
            var getCurrentRun = (delegate* unmanaged[Stdcall]<IntPtr, DWRITE_COLOR_GLYPH_RUN**, int>)table[4];
            while (true)
            {
                int hasRun = 0;
                Marshal.ThrowExceptionForHR(moveNext(layers, &hasRun));
                if (hasRun == 0)
                    return true;
                DWRITE_COLOR_GLYPH_RUN* layer = null;
                Marshal.ThrowExceptionForHR(getCurrentRun(layers, &layer));
                Color color =
                    layer->PaletteIndex == 0xFFFF
                        ? foreground
                        : new Color(
                            ToByte(layer->Red),
                            ToByte(layer->Green),
                            ToByte(layer->Blue),
                            ToByte(layer->Alpha * foreground.A / 255f)
                        );
                void* brush = ComInterfaceMarshaller<ID2D1SolidColorBrush>.ConvertToUnmanaged(GetBrush(color));
                try
                {
                    var at = new D2D1_POINT_2F(layer->BaselineOriginX, layer->BaselineOriginY);
                    _rt.DrawGlyphRun(at, (IntPtr)(&layer->GlyphRun), (IntPtr)brush, 0);
                }
                finally
                {
                    ComInterfaceMarshaller<ID2D1SolidColorBrush>.Free(brush);
                }
            }
        }
        finally
        {
            if (layers != IntPtr.Zero)
                Marshal.Release(layers);
            Marshal.Release(factory2);
        }

        static byte ToByte(float channel) => (byte)MathF.Round(Math.Clamp(channel, 0, 1) * 255);
    }

    // Draws color glyphs as on a target without ID2D1DeviceContext7 from here on.
    internal void DropColorGlyphContextForTest()
    {
        ReleaseColorGlyphContext();
        _colorGlyphContextChecked = true;
    }

    private unsafe void EnsureColorGlyphContext()
    {
        if (_colorGlyphContextChecked)
            return;
        _colorGlyphContextChecked = true;
        void* target = ComInterfaceMarshaller<ID2D1RenderTarget>.ConvertToUnmanaged(_rt);
        try
        {
            var iid = new Guid("ec891cf7-9b69-4851-9def-4e0915771e62");
            int hr = Marshal.QueryInterface((IntPtr)target, in iid, out _colorGlyphContext);
            if (hr < 0)
                _colorGlyphContext = IntPtr.Zero;
        }
        finally
        {
            ComInterfaceMarshaller<ID2D1RenderTarget>.Free(target);
        }
    }

    internal bool SupportsColorGlyphs
    {
        get
        {
            EnsureColorGlyphContext();
            return _colorGlyphContext != IntPtr.Zero;
        }
    }

    private void ReleaseColorGlyphContext()
    {
        var context = Interlocked.Exchange(ref _colorGlyphContext, IntPtr.Zero);
        if (context != IntPtr.Zero)
            Marshal.Release(context);
    }
}
