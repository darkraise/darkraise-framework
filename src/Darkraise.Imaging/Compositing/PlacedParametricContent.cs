using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Compositing;

// Adapts a PlacedContent to the compositor's buffer seam (FR-DOC-12). The placement matrix is never baked
// into pixels: the source is inverse-mapped and filtered on every composite, so the layer's stored bytes
// stay the originals no matter how many transforms have been committed. Sampling reuses the shared
// resampling machinery (Resampler's per-tile source cache and ResampleKernels' weights) rather than a
// second kernel implementation, and picks its filter with the same minification rule a commit uses.
//
// An exactly-integer source coordinate — which is what an identity or integer-translation placement
// produces — yields kernel weights of (…, 0, 1, 0, …) for every filter here, so the acceptance case is
// pixel-exact rather than merely close.
internal sealed class PlacedParametricContent : IBufferParametricContent
{
    private readonly TileSurface _source;
    private readonly Matrix3x2D _transform;

    internal PlacedParametricContent(PlacedContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        _source =
            content.Source
            ?? throw new ArgumentException("Placed content carries no source.", nameof(content));
        _transform = content.Transform;
    }

    void IBufferParametricContent.RasterizeToBuffer(
        RectI region,
        double scale,
        Span<byte> dest,
        TileFormat format,
        CancellationToken ct
    )
    {
        ct.ThrowIfCancellationRequested();
        if (region.IsEmpty)
            return;

        var device = Matrix3x2D.Scale(scale, scale) * _transform; // source pixels -> device pixels
        if (Math.Abs(device.Determinant) < 1e-12)
            return; // degenerate placement: nothing to sample through
        var inverse = device.Invert();

        var filter = PerTypeTransform.CommitFilterFor(ResampleFilter.Bicubic, device);
        var (axisX, axisY) = new AffineTransform(inverse).SourceAxisScale();
        double widenX = Math.Max(1.0, axisX),
            widenY = Math.Max(1.0, axisY);

        var footprint = Footprint(device, filter, Math.Max(widenX, widenY), region);
        if (footprint.IsEmpty)
            return;

        int sourceMax = _source.Format.Depth == PixelDepth.Unorm16 ? 65535 : 255;
        bool destWide = format.Depth == PixelDepth.Unorm16;
        double invSourceMax = 1.0 / sourceMax;
        var cache = new Resampler.SourceTileCache(_source);
        var wx = new double[Resampler.MaxCount(filter, widenX)];
        var wy = new double[Resampler.MaxCount(filter, widenY)];

        for (int y = footprint.Y; y < footprint.Bottom; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = footprint.X; x < footprint.Right; x++)
            {
                var sp = inverse.Transform(new PointD(x + 0.5, y + 0.5));
                var (r, g, b, a) = Sample(
                    cache,
                    filter,
                    sp,
                    widenX,
                    widenY,
                    wx,
                    wy,
                    sourceMax,
                    invSourceMax
                );
                if (a == 0)
                    continue;
                Write(
                    dest,
                    ((y - region.Y) * region.Width) + (x - region.X),
                    r,
                    g,
                    b,
                    a,
                    sourceMax,
                    destWide
                );
            }
        }
    }

    // Destination pixels that can see any source pixel: the source rect grown by the filter's source-space
    // radius, mapped forward and clipped to the requested region. Without this the sampler would evaluate a
    // full kernel per pixel across the whole tile, almost all of it outside the placed content.
    private RectI Footprint(in Matrix3x2D device, ResampleFilter filter, double widen, RectI region)
    {
        double pad = ResampleKernels.Radius(filter) * widen;
        var grown = new RectD(
            -pad,
            -pad,
            _source.Size.Width + (2 * pad),
            _source.Size.Height + (2 * pad)
        );
        var mapped = MapBounds(grown, device);
        int x0 = (int)Math.Floor(mapped.X),
            y0 = (int)Math.Floor(mapped.Y);
        int x1 = (int)Math.Ceiling(mapped.X + mapped.Width),
            y1 = (int)Math.Ceiling(mapped.Y + mapped.Height);
        return RectI.Intersect(new RectI(x0, y0, x1 - x0, y1 - y0), region);
    }

    private static (int R, int G, int B, int A) Sample(
        Resampler.SourceTileCache cache,
        ResampleFilter filter,
        PointD sp,
        double widenX,
        double widenY,
        double[] wx,
        double[] wy,
        int sourceMax,
        double invSourceMax
    )
    {
        if (filter == ResampleFilter.Nearest)
        {
            int nx = (int)Math.Floor(sp.X),
                ny = (int)Math.Floor(sp.Y);
            return cache.TryRead(nx, ny, out int nr, out int ng, out int nb, out int na)
                ? (nr, ng, nb, na)
                : (0, 0, 0, 0);
        }
        var (sx0, cntX) = ResampleKernels.BuildWeights(filter, sp.X - 0.5, widenX, wx);
        var (sy0, cntY) = ResampleKernels.BuildWeights(filter, sp.Y - 0.5, widenY, wy);
        double accR = 0,
            accG = 0,
            accB = 0,
            accA = 0;
        for (int j = 0; j < cntY; j++)
        {
            int iy = sy0 + j;
            double wyj = wy[j];
            for (int i = 0; i < cntX; i++)
            {
                if (!cache.TryRead(sx0 + i, iy, out int r, out int g, out int b, out int a))
                    continue;
                double w = wyj * wx[i];
                double an = a * invSourceMax; // filter in premultiplied space (straight-alpha correctness)
                accR += w * r * an;
                accG += w * g * an;
                accB += w * b * an;
                accA += w * a;
            }
        }
        return Resampler.Resolve(accR, accG, accB, accA, sourceMax);
    }

    // Straight BGRA into the caller's dense region-local buffer, converted to the document's depth when the
    // placed source was authored at the other one.
    private static void Write(
        Span<byte> dest,
        int i,
        int r,
        int g,
        int b,
        int a,
        int sourceMax,
        bool destWide
    )
    {
        bool sourceWide = sourceMax == 65535;
        if (destWide)
        {
            var d = MemoryMarshal.Cast<byte, ushort>(dest);
            d[i * 4] = Widen(b, sourceWide);
            d[(i * 4) + 1] = Widen(g, sourceWide);
            d[(i * 4) + 2] = Widen(r, sourceWide);
            d[(i * 4) + 3] = Widen(a, sourceWide);
        }
        else
        {
            dest[i * 4] = Narrow(b, sourceWide);
            dest[(i * 4) + 1] = Narrow(g, sourceWide);
            dest[(i * 4) + 2] = Narrow(r, sourceWide);
            dest[(i * 4) + 3] = Narrow(a, sourceWide);
        }
    }

    private static ushort Widen(int v, bool sourceWide) =>
        sourceWide ? (ushort)v : DepthMath.Expand8To16((byte)v);

    private static byte Narrow(int v, bool sourceWide) =>
        sourceWide ? DepthMath.Reduce16To8((ushort)v) : (byte)v;

    private static RectD MapBounds(RectD r, in Matrix3x2D m)
    {
        var p0 = m.Transform(new PointD(r.X, r.Y));
        var p1 = m.Transform(new PointD(r.X + r.Width, r.Y));
        var p2 = m.Transform(new PointD(r.X + r.Width, r.Y + r.Height));
        var p3 = m.Transform(new PointD(r.X, r.Y + r.Height));
        double minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        double minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        double maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        double maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }
}
