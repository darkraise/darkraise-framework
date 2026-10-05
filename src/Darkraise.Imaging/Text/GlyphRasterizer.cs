using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging.Interop;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Text;

// A custom IDWriteTextRenderer (doc 07 §Glyph rasterization) exposed to DirectWrite as a COM-callable
// wrapper via [GeneratedComClass]. DirectWrite calls DrawGlyphRun once per run during IDWriteTextLayout::
// Draw; the callback stays trivial — it snapshots each run's fields out of the transient native pointer and
// AddRefs the font face — and the actual CreateGlyphRunAnalysis → CreateAlphaTexture(CLEARTYPE_3x1) →
// average-3-subpixels → source-over pass runs afterwards in RenderInto. Coverage × run color accumulates
// as straight (non-premultiplied) RGBA at document depth. COM callback bodies never throw into native
// (an escaped exception at the ABI boundary is fatal); each returns an HRESULT explicitly.
[GeneratedComClass]
internal sealed partial class GlyphRasterizer : IDWriteTextRenderer
{
    private const int S_OK = 0;
    private const int E_FAIL = unchecked((int)0x80004005);

    private readonly List<CapturedRun> _runs = new();

    // --- IDWritePixelSnapping ---

    public int IsPixelSnappingDisabled(nint clientDrawingContext, out int isDisabled)
    {
        isDisabled = 1; // keep the exact subpixel origins we position; no grid snapping (deterministic)
        return S_OK;
    }

    public int GetCurrentTransform(nint clientDrawingContext, out DWriteMatrix transform)
    {
        transform = new DWriteMatrix
        {
            M11 = 1f,
            M12 = 0f,
            M21 = 0f,
            M22 = 1f,
            Dx = 0f,
            Dy = 0f,
        };
        return S_OK;
    }

    public int GetPixelsPerDip(nint clientDrawingContext, out float pixelsPerDip)
    {
        pixelsPerDip = 1f;
        return S_OK;
    }

    // --- IDWriteTextRenderer ---

    public unsafe int DrawGlyphRun(
        nint clientDrawingContext,
        float baselineOriginX,
        float baselineOriginY,
        int measuringMode,
        nint glyphRun,
        nint glyphRunDescription,
        nint clientDrawingEffect
    )
    {
        try
        {
            if (glyphRun == 0)
                return S_OK;
            var run = *(DWriteGlyphRun*)glyphRun;
            int count = checked((int)run.GlyphCount);
            var indices = new ushort[count];
            var advances = new float[count];
            var offsets = new DWriteGlyphOffset[count];
            if (count > 0)
            {
                new ReadOnlySpan<ushort>((void*)run.GlyphIndices, count).CopyTo(indices);
                new ReadOnlySpan<float>((void*)run.GlyphAdvances, count).CopyTo(advances);
                if (run.GlyphOffsets != 0)
                    new ReadOnlySpan<DWriteGlyphOffset>((void*)run.GlyphOffsets, count).CopyTo(
                        offsets
                    );
            }
            if (run.FontFace != 0)
                Marshal.AddRef(run.FontFace); // outlive the callback; released in RenderInto
            _runs.Add(
                new CapturedRun(
                    run.FontFace,
                    run.FontEmSize,
                    indices,
                    advances,
                    offsets,
                    run.IsSideways,
                    run.BidiLevel,
                    baselineOriginX,
                    baselineOriginY,
                    measuringMode
                )
            );
            return S_OK;
        }
        catch
        {
            return E_FAIL;
        }
    }

    public int DrawUnderline(
        nint clientDrawingContext,
        float baselineOriginX,
        float baselineOriginY,
        nint underline,
        nint clientDrawingEffect
    ) => S_OK;

    public int DrawStrikethrough(
        nint clientDrawingContext,
        float baselineOriginX,
        float baselineOriginY,
        nint strikethrough,
        nint clientDrawingEffect
    ) => S_OK;

    public int DrawInlineObject(
        nint clientDrawingContext,
        float originX,
        float originY,
        nint inlineObject,
        int isSideways,
        int isRightToLeft,
        nint clientDrawingEffect
    ) => S_OK;

    // Runs the captured glyph runs through DirectWrite glyph-run analysis and writes straight RGBA into the
    // request's target region. `transform` is null for the canonical scale-1.0 / identity path (baseline
    // origins are already in document pixels); otherwise it carries content-transform × scale.
    //
    // All glyphs in one content unit currently share the base color (per-run color override is deferred),
    // so straight RGBA is exactly the base color wherever coverage exists and transparent elsewhere — only
    // the alpha channel accumulates. Alpha compositing is pure integer source-over so the output is
    // bit-identical across build configurations (a float path rounds AA-edge pixels differently under
    // Release JIT, which would desync a checked-in golden). Coverage is DirectWrite's CLEARTYPE_3x1 texture
    // averaged over its three subpixels, modulated by the color's own alpha (doc 07 §Glyph rasterization).
    public void RenderInto(
        IDWriteFactory factory,
        ColorRgba color,
        DWriteMatrix? transform,
        in ContentRasterRequest request
    )
    {
        var region = request.Region;
        if (region.IsEmpty)
        {
            ReleaseFontFaces();
            return;
        }
        var alpha = AccumulateCoverage(factory, transform, region, color.A);
        WriteToTarget(request.Target, region, alpha, region.Width, color);
    }

    // Read-only compositor sink (doc 07 buffer seam): same coverage accumulation as RenderInto, written into
    // a caller-owned dense region-local BGRA buffer instead of a SurfaceWriter's tiles.
    internal void RenderIntoBuffer(
        IDWriteFactory factory,
        ColorRgba color,
        DWriteMatrix? transform,
        RectI region,
        Span<byte> dest,
        TileFormat format
    )
    {
        if (region.IsEmpty)
        {
            ReleaseFontFaces();
            return;
        }
        var alpha = AccumulateCoverage(factory, transform, region, color.A);
        WriteToBuffer(dest, region, alpha, region.Width, color, format);
    }

    // Runs the captured glyph runs through DirectWrite glyph-run analysis into a straight-coverage buffer
    // (0..255) for the region, modulated by the color's alpha. Releases the AddRef'd font faces exactly once.
    private unsafe byte[] AccumulateCoverage(
        IDWriteFactory factory,
        DWriteMatrix? transform,
        RectI region,
        byte colorAlpha
    )
    {
        int w = region.Width;
        var alpha = new byte[w * region.Height]; // accumulated straight coverage, 0..255
        DWriteMatrix mtx = transform ?? default;
        try
        {
            foreach (var run in _runs)
            {
                if (run.FontFace == 0 || run.Indices.Length == 0)
                    continue;
                // mtx is an unmanaged stack local; its address is stable without pinning.
                nint transformPtr = transform is null ? 0 : (nint)(&mtx);
                fixed (ushort* pIndices = run.Indices)
                fixed (float* pAdvances = run.Advances)
                fixed (DWriteGlyphOffset* pOffsets = run.Offsets)
                {
                    var native = new DWriteGlyphRun
                    {
                        FontFace = run.FontFace,
                        FontEmSize = run.EmSize,
                        GlyphCount = (uint)run.Indices.Length,
                        GlyphIndices = (nint)pIndices,
                        GlyphAdvances = (nint)pAdvances,
                        GlyphOffsets = (nint)pOffsets,
                        IsSideways = run.IsSideways,
                        BidiLevel = run.BidiLevel,
                    };
                    int hr = factory.CreateGlyphRunAnalysis(
                        in native,
                        1f, // pixelsPerDip; any scale is carried by `transform`
                        transformPtr,
                        DWrite.RenderingModeNaturalSymmetric,
                        run.MeasuringMode,
                        run.BaselineOriginX,
                        run.BaselineOriginY,
                        out var analysis
                    );
                    if (hr < 0 || analysis is null)
                        continue;
                    try
                    {
                        CompositeRun(analysis, region, alpha, w, colorAlpha);
                    }
                    finally
                    {
                        ((ComObject)(object)analysis).FinalRelease();
                    }
                }
            }
        }
        finally
        {
            ReleaseFontFaces();
        }
        return alpha;
    }

    private static unsafe void CompositeRun(
        IDWriteGlyphRunAnalysis analysis,
        RectI region,
        byte[] alpha,
        int w,
        byte colorAlpha
    )
    {
        int bhr = analysis.GetAlphaTextureBounds(DWrite.TextureClearType3x1, out var bounds);
        if (bhr < 0)
            return;
        int bw = bounds.Right - bounds.Left;
        int bh = bounds.Bottom - bounds.Top;
        if (bw <= 0 || bh <= 0)
            return;
        // The accumulate loop below discards every texel outside `region`, so a run that misses the
        // region contributes nothing — and rasterizing its texture first is where the whole cost is.
        // A tile composite asks for one 256x256 region at a time while a run can be a whole text line.
        if (
            bounds.Right <= region.X
            || bounds.Left >= region.Right
            || bounds.Bottom <= region.Y
            || bounds.Top >= region.Bottom
        )
            return;
        int bufSize = checked(bw * bh * 3); // CLEARTYPE_3x1: three subpixel bytes per pixel
        var texture = new byte[bufSize];
        fixed (byte* pTexture = texture)
        {
            int chr = analysis.CreateAlphaTexture(
                DWrite.TextureClearType3x1,
                in bounds,
                pTexture,
                (uint)bufSize
            );
            if (chr < 0)
                return;
        }

        for (int ty = 0; ty < bh; ty++)
        {
            int docY = bounds.Top + ty;
            if (docY < region.Y || docY >= region.Bottom)
                continue;
            int accRow = (docY - region.Y) * w;
            for (int tx = 0; tx < bw; tx++)
            {
                int docX = bounds.Left + tx;
                if (docX < region.X || docX >= region.Right)
                    continue;
                int t = (ty * bw + tx) * 3;
                int cov = (texture[t] + texture[t + 1] + texture[t + 2] + 1) / 3; // 0..255 grayscale
                if (cov == 0)
                    continue;
                int srcA = (cov * colorAlpha + 127) / 255; // modulate coverage by the color's alpha
                if (srcA == 0)
                    continue;
                int idx = accRow + (docX - region.X);
                int dstA = alpha[idx];
                int outA = srcA + (dstA * (255 - srcA) + 127) / 255; // integer source-over
                alpha[idx] = (byte)(outA > 255 ? 255 : outA);
            }
        }
    }

    private static void WriteToTarget(
        SurfaceWriter target,
        RectI region,
        byte[] alpha,
        int w,
        ColorRgba color
    )
    {
        bool wide = target.Format.Depth == PixelDepth.Unorm16;
        const int ts = TileFormat.TileSize;
        foreach (var tile in TileMath.TilesCovering(region))
        {
            var span = target.GetTileSpan(tile);
            var span16 = wide ? MemoryMarshal.Cast<byte, ushort>(span) : default;
            int tileX0 = tile.X * ts;
            int tileY0 = tile.Y * ts;
            int x0 = Math.Max(region.X, tileX0);
            int x1 = Math.Min(region.Right, tileX0 + ts);
            int y0 = Math.Max(region.Y, tileY0);
            int y1 = Math.Min(region.Bottom, tileY0 + ts);
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int a = alpha[(y - region.Y) * w + (x - region.X)];
                // Straight alpha: the color is full wherever coverage exists, transparent otherwise.
                int r = a > 0 ? color.R : 0;
                int g = a > 0 ? color.G : 0;
                int b = a > 0 ? color.B : 0;
                int i = (y - tileY0) * ts + (x - tileX0);
                if (wide)
                {
                    // 16-bit target: expand each 8-bit straight sample by ×257 (doc 03 canon).
                    span16[i * 4] = (ushort)(b * 257);
                    span16[i * 4 + 1] = (ushort)(g * 257);
                    span16[i * 4 + 2] = (ushort)(r * 257);
                    span16[i * 4 + 3] = (ushort)(a * 257);
                }
                else
                {
                    span[i * 4] = (byte)b;
                    span[i * 4 + 1] = (byte)g;
                    span[i * 4 + 2] = (byte)r;
                    span[i * 4 + 3] = (byte)a;
                }
            }
        }
    }

    // Dense region-local sibling of WriteToTarget: straight BGRA (color where covered, transparent
    // elsewhere) at the target depth, row-major over `region`. Mirrors the tile writer's channel order and
    // ×257 16-bit expansion so a composited glyph is byte-identical to the SurfaceWriter path.
    private static void WriteToBuffer(
        Span<byte> dest,
        RectI region,
        byte[] alpha,
        int w,
        ColorRgba color,
        TileFormat format
    )
    {
        int n = w * region.Height;
        if (format.Depth == PixelDepth.Unorm16)
        {
            var d16 = MemoryMarshal.Cast<byte, ushort>(dest);
            for (int i = 0; i < n; i++)
            {
                int a = alpha[i];
                d16[i * 4] = (ushort)((a > 0 ? color.B : 0) * 257);
                d16[i * 4 + 1] = (ushort)((a > 0 ? color.G : 0) * 257);
                d16[i * 4 + 2] = (ushort)((a > 0 ? color.R : 0) * 257);
                d16[i * 4 + 3] = (ushort)(a * 257);
            }
        }
        else
        {
            for (int i = 0; i < n; i++)
            {
                int a = alpha[i];
                dest[i * 4] = a > 0 ? color.B : (byte)0;
                dest[i * 4 + 1] = a > 0 ? color.G : (byte)0;
                dest[i * 4 + 2] = a > 0 ? color.R : (byte)0;
                dest[i * 4 + 3] = (byte)a;
            }
        }
    }

    private void ReleaseFontFaces()
    {
        foreach (var run in _runs)
            if (run.FontFace != 0)
                Marshal.Release(run.FontFace);
        _runs.Clear();
    }

    private readonly record struct CapturedRun(
        nint FontFace,
        float EmSize,
        ushort[] Indices,
        float[] Advances,
        DWriteGlyphOffset[] Offsets,
        int IsSideways,
        uint BidiLevel,
        float BaselineOriginX,
        float BaselineOriginY,
        int MeasuringMode
    );
}
