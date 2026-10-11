using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Ops.Paint;

/// <summary>
/// What colour a filled pixel should become, sampled at the pixel's CENTRE in document space — callers
/// pass <c>x + 0.5</c>, <c>y + 0.5</c>, which is what <see cref="GradientRenderer.Render"/> already
/// does. Sampling at the corner instead shifts a gradient by half a pixel: invisible on a wide ramp and
/// obvious on a narrow one.
///
/// <para>Always 16-bit straight RGBA, whatever the target's depth. That is what
/// <see cref="GradientSampler"/> already produces, and it is what lets <see cref="RasterFill"/> blend at
/// full precision and quantize exactly once.</para>
/// </summary>
internal interface IFillSource
{
    void Sample16(double docX, double docY, out int r16, out int g16, out int b16, out int a16);
}

/// <summary>One colour everywhere. The 8-bit channels widen exactly (×257).</summary>
internal sealed class SolidFillSource(ColorRgba color) : IFillSource
{
    private readonly int _r = color.R * 257;
    private readonly int _g = color.G * 257;
    private readonly int _b = color.B * 257;
    private readonly int _a = color.A * 257;

    public void Sample16(double docX, double docY, out int r16, out int g16, out int b16, out int a16)
    {
        r16 = _r;
        g16 = _g;
        b16 = _b;
        a16 = _a;
    }
}

/// <summary>
/// How a fill meets the pixels already there. <see cref="Over"/> is the colour fill's, the bucket's and the
/// gradient's source-over. <see cref="Replace"/> is content-aware fill's: the source's own colour AND
/// alpha take the pixel's place, so a synthesized background with partial alpha removes an object rather
/// than blending over it.
/// </summary>
internal enum FillComposite
{
    Over,
    Replace,
}

/// <summary>The surface a fill produced and the canvas rect it touched.</summary>
internal readonly record struct FillResult(TileSurface Surface, RectI Region);

/// <summary>
/// Writing a colour into raster pixels through the selection (FR-SEL-01). The one place the coverage
/// lerp, the depth handling and the copy-on-write discipline live, so the paint bucket, the gradient and
/// <c>Edit ▸ Fill</c> cannot disagree about any of them.
///
/// <para>Built on <c>ClearSelectionCommand</c>'s skeleton, which already gets the mechanical parts
/// right: guard the raster target, intersect the coverage bounds with the layer, and open a tile's span
/// only on its first covered pixel so a tile the region misses is never cloned.</para>
///
/// <para>Four rules, each pinned because each has more than one defensible answer and the wrong one
/// fails silently:</para>
/// <list type="number">
/// <item><b>Integer, Normal-mode only.</b> The composite is <see cref="PaintComposite.Over"/>, shared
/// with the brush rather than reimplemented. Its sibling <c>BlendMath.OverPixel</c> covers all 28 blend
/// modes but works in float, and the integer path exists precisely because a float source-over rounds
/// AA-edge pixels differently per config.</item>
/// <item><b>Blend first, coverage second.</b> The fully-selected result R is computed, then
/// <see cref="CoverageMath.Apply"/> lerps the original toward it. A fill that disagreed with the brush
/// about that order would put two tools' soft edges on different footings.</item>
/// <item><b>Region and selection combine with <c>Math.Min</c></b>, matching
/// <c>MaskCombine</c>'s own intersect — so a bucket click inside a selection produces the same picture
/// as a magic-wand intersect followed by a fill.</item>
/// <item><b>Blend at 16 bits, quantize ONCE at the 8-bit write.</b> Dithering the source before the
/// composite feeds noise through the blend; quantizing last keeps the dither doing the one job it
/// exists for.</item>
/// </list>
/// </summary>
internal static class RasterFill
{
    private const int T = TileFormat.TileSize;
    private const int W = 65535; // Unorm16 unit, matching PaintComposite

    /// <param name="region">
    /// An extra coverage mask — the paint bucket's grown region. Null means the selection alone.
    /// </param>
    /// <param name="dither">
    /// Whether the 8-bit quantize applies the ±0.5-LSB hash dither. Off for a solid fill, where it would
    /// only speckle a flat colour; the gradient asks for it.
    /// </param>
    /// <param name="ctx">The command context the fill records into.</param>
    /// <param name="layer">The raster layer being filled.</param>
    /// <param name="opacity">The fill opacity, 0 to 1.</param>
    /// <param name="source">What each covered pixel is filled with.</param>
    /// <param name="composite">How the fill combines with the existing pixels.</param>
    internal static FillResult? Apply(
        CommandContext ctx,
        RasterLayer layer,
        MaskSurface? region,
        float opacity,
        IFillSource source,
        bool dither,
        FillComposite composite = FillComposite.Over
    )
    {
        using var coverage = SelectionCoverage.ForRevision(ctx.Revision);
        var offset = layer.Offset;
        var size = layer.Surface.Size;
        var bounds = RectI.Intersect(coverage.Bounds, new RectI(offset.X, offset.Y, size.Width, size.Height));
        if (bounds.IsEmpty)
            return null; // nothing of this layer is selected

        bool is16 = layer.Surface.Format.Depth == PixelDepth.Unorm16;
        var selection = new SelectionReader(coverage, ctx.Revision.CanvasSize);
        var regionReader = region is null ? null : new MaskTileReader(region);
        int opq = (int)MathF.Round(opacity * W);

        int x0 = bounds.X - offset.X,
            y0 = bounds.Y - offset.Y;
        int x1 = bounds.Right - offset.X,
            y1 = bounds.Bottom - offset.Y;

        using var writer = ctx.OpenWriter(layer.Surface);
        for (int ty = y0 / T; ty <= (y1 - 1) / T; ty++)
        for (int tx = x0 / T; tx <= (x1 - 1) / T; tx++)
        {
            Span<byte> tile = default;
            Span<ushort> tile16 = default;
            bool opened = false;
            int rowEnd = Math.Min(y1, (ty + 1) * T);
            int colEnd = Math.Min(x1, (tx + 1) * T);
            for (int ly = Math.Max(y0, ty * T); ly < rowEnd; ly++)
            for (int lx = Math.Max(x0, tx * T); lx < colEnd; lx++)
            {
                int cx = lx + offset.X,
                    cy = ly + offset.Y;
                int cov = selection.At(cx, cy);
                if (cov == 0)
                    continue;
                if (regionReader is not null)
                {
                    // Rule 3: Math.Min, not multiplication.
                    int grown = regionReader.At(cx, cy);
                    if (grown < cov)
                        cov = grown;
                    if (cov == 0)
                        continue;
                }

                // Rule 1: the pixel CENTRE.
                source.Sample16(cx + 0.5, cy + 0.5, out int sr, out int sg, out int sb, out int sa);
                int ea = (int)(((long)opq * sa + (W / 2)) / W); // effective alpha, Unorm16
                if (ea == 0 && composite == FillComposite.Over)
                    continue; // a fully transparent source pixel writes nothing

                if (!opened)
                {
                    // Opened on the first covered pixel only: GetTileSpan copy-on-writes the baseline
                    // tile, so a tile the coverage misses entirely is never cloned.
                    tile = writer.GetTileSpan(new TileIndex(tx, ty));
                    if (is16)
                        tile16 = MemoryMarshal.Cast<byte, ushort>(tile);
                    opened = true;
                }

                int p = (((ly % T) * T) + (lx % T)) * 4;
                // Rule 4: everything below runs at 16 bits, whatever the target depth.
                int preB = is16 ? tile16[p] : tile[p] * 257;
                int preG = is16 ? tile16[p + 1] : tile[p + 1] * 257;
                int preR = is16 ? tile16[p + 2] : tile[p + 2] * 257;
                int preA = is16 ? tile16[p + 3] : tile[p + 3] * 257;

                int wB,
                    wG,
                    wR,
                    wA;
                if (composite == FillComposite.Replace)
                {
                    // Lerp in premultiplied space by coverage × opacity, un-premultiplied at store.
                    double t = (opq / (double)W) * (cov / 255.0);
                    double oa = preA / (double)W,
                        na = sa / (double)W;
                    double a = oa + (na - oa) * t;
                    int Mix(int o, int n)
                    {
                        if (a <= 0)
                            return 0;
                        double po = o / (double)W * oa,
                            pn = n / (double)W * na;
                        return (int)Math.Round(Math.Clamp((po + (pn - po) * t) / a, 0, 1) * W, MidpointRounding.AwayFromZero);
                    }
                    wB = Mix(preB, sb);
                    wG = Mix(preG, sg);
                    wR = Mix(preR, sr);
                    wA = (int)Math.Round(a * W, MidpointRounding.AwayFromZero);
                }
                else
                {
                    // Rule 2: blend first...
                    PaintComposite.Over(
                        ea,
                        sb,
                        sg,
                        sr,
                        preB,
                        preG,
                        preR,
                        preA,
                        is16: true,
                        out int rB,
                        out int rG,
                        out int rR,
                        out int rA
                    );
                    // ...coverage second. At 255 the lerp returns R exactly, so the fast path is free.
                    wB = cov == 255 ? rB : CoverageMath.Apply(preB, rB, cov);
                    wG = cov == 255 ? rG : CoverageMath.Apply(preG, rG, cov);
                    wR = cov == 255 ? rR : CoverageMath.Apply(preR, rR, cov);
                    wA = cov == 255 ? rA : CoverageMath.Apply(preA, rA, cov);
                }

                if (is16)
                {
                    tile16[p] = (ushort)wB;
                    tile16[p + 1] = (ushort)wG;
                    tile16[p + 2] = (ushort)wR;
                    tile16[p + 3] = (ushort)wA;
                }
                else
                {
                    // The single quantize. Channel indices match GradientRenderer's so a dithered fill
                    // and a dithered gradient render lay down the same noise pattern.
                    tile[p] = GradientMath.Quantize8(wB, cx, cy, 2, dither);
                    tile[p + 1] = GradientMath.Quantize8(wG, cx, cy, 1, dither);
                    tile[p + 2] = GradientMath.Quantize8(wR, cx, cy, 0, dither);
                    tile[p + 3] = GradientMath.Quantize8(wA, cx, cy, 3, dither);
                }
            }
        }

        var surface = writer.Complete(out var pixelDelta);
        ctx.RecordDelta(pixelDelta);
        return new FillResult(surface, bounds);
    }
}

/// <summary>
/// Per-pixel reader over a plain <see cref="MaskSurface"/>, caching the current tile.
/// <c>MaskReads.Clamped</c> leases a tile per call, which is fine for the four-neighbour probe it was
/// written for and far too slow for a fill that walks every pixel of a layer. Mirrors
/// <c>SelectionReader</c>, including its uniform-tile fast path.
/// </summary>
internal sealed class MaskTileReader(MaskSurface mask)
{
    private TileIndex _cached = new(int.MinValue, int.MinValue);
    private byte[]? _data;
    private byte _uniform;
    private bool _isUniform;

    public byte At(int canvasX, int canvasY)
    {
        if ((uint)canvasX >= (uint)mask.Size.Width || (uint)canvasY >= (uint)mask.Size.Height)
            return 0;
        var tile = new TileIndex(canvasX / TileFormat.TileSize, canvasY / TileFormat.TileSize);
        if (tile != _cached)
            Load(tile);
        if (_isUniform)
            return _uniform;
        int i = ((canvasY % TileFormat.TileSize) * TileFormat.TileSize) + (canvasX % TileFormat.TileSize);
        return _data![i];
    }

    private void Load(TileIndex tile)
    {
        _cached = tile;
        if (mask.Surface.TryGetUniform(tile, out ulong value))
        {
            _isUniform = true;
            _uniform = (byte)value;
            return;
        }
        _isUniform = false;
        using var lease = mask.Surface.ReadTile(tile);
        _data ??= new byte[TileFormat.Alpha8.BytesPerTile];
        lease.Pixels.CopyTo(_data);
    }
}
