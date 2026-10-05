using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Vector;

// Adapts a ShapeContent to the IParametricContent seam (doc 07 §Vector rasterization). Flattens the
// geometry, fills it, then composites the stroke over the fill, and writes straight (non-premultiplied)
// RGBA into request.Target — the caller owns the writer's delta/publication. Compositing runs in a local
// straight-RGBA region buffer with integer source-over so the golden-feeding pixels are bit-identical
// across build configurations. The buffer's depth matches the target: an 8-bit target composites in an
// 8-bit accumulator; a 16-bit target composites in a 16-bit accumulator that samples gradients straight
// through GradientSampler.Sample16 with no 8-bit round-trip and no dither, so gradient-filled shapes on
// 16-bit documents render true 16-bit (never banded, never dithered — doc 05 dithering canon). Solid fills
// are lossless either way (an 8-bit color is exactly color*257 at 16-bit).
public sealed class ShapeParametricContent : IParametricContent, IBufferParametricContent
{
    private readonly ShapeContent _content;
    private readonly int _contentVersion;

    public ShapeParametricContent(ShapeContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        _content = content;
        _contentVersion = content.GetHashCode();
    }

    // Cache token for doc 01's per-(ContentVersion, scale) raster cache; changes when the content does.
    public int ContentVersion => _contentVersion;

    public RectD ContentBoundsDoc => ComputeBounds();

    public void Rasterize(in ContentRasterRequest request)
    {
        request.Ct.ThrowIfCancellationRequested();
        var region = request.Region;
        if (region.IsEmpty)
            return;
        if (request.Target.Format.Depth == PixelDepth.Unorm16)
            WriteToTarget16(
                request.Target,
                region,
                Accumulate16(region, request.Scale),
                region.Width
            );
        else
            WriteToTarget8(
                request.Target,
                region,
                Accumulate8(region, request.Scale),
                region.Width
            );
    }

    // Read-only compositor sink (doc 07 buffer seam): the same fill/stroke accumulation as Rasterize written
    // into a caller-owned dense region-local BGRA buffer instead of a SurfaceWriter's tiles.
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
        if (format.Depth == PixelDepth.Unorm16)
            WriteBuffer16(dest, region, Accumulate16(region, scale));
        else
            WriteBuffer8(dest, region, Accumulate8(region, scale));
    }

    // Shared coverage build: flatten and device-transform the geometry once, then rasterize the fill and
    // stroke coverage masks for the region. Depth-independent — the per-depth paint follows in Accumulate.
    private (byte[]? Fill, byte[]? Stroke, Matrix3x2D Inverse, RectD DocBounds) BuildCoverage(
        RectI region,
        double scale
    )
    {
        var device = Matrix3x2D.Scale(scale, scale) * _content.Transform;
        var inverse = device.Invert();
        double deviceScale = Math.Sqrt(Math.Abs(device.Determinant));
        var docBounds = GeometryBounds(); // document-space bounds for BoundsRelative gradients

        var subpaths = GeometryFlattener.Flatten(_content.Geometry);
        foreach (var sp in subpaths)
            for (int i = 0; i < sp.Points.Count; i++)
                sp.Points[i] = device.Transform(sp.Points[i]);

        byte[]? fillCov = _content.Fill is not null ? BuildFillCoverage(subpaths, region) : null;
        byte[]? strokeCov = _content.Stroke is { } stroke
            ? BuildStrokeCoverage(stroke, subpaths, region, device, deviceScale)
            : null;
        return (fillCov, strokeCov, inverse, docBounds);
    }

    private byte[] Accumulate8(RectI region, double scale)
    {
        var (fillCov, strokeCov, inverse, docBounds) = BuildCoverage(region, scale);
        var acc = new byte[region.Width * region.Height * 4]; // straight RGBA accumulator, transparent
        if (fillCov is not null)
            ApplyPaint8(_content.Fill!, fillCov, region, acc, inverse, docBounds);
        if (strokeCov is not null)
            ApplyPaint8(_content.Stroke!.Paint, strokeCov, region, acc, inverse, docBounds);
        return acc;
    }

    private ushort[] Accumulate16(RectI region, double scale)
    {
        var (fillCov, strokeCov, inverse, docBounds) = BuildCoverage(region, scale);
        var acc = new ushort[region.Width * region.Height * 4]; // straight RGBA accumulator, transparent
        if (fillCov is not null)
            ApplyPaint16(_content.Fill!, fillCov, region, acc, inverse, docBounds);
        if (strokeCov is not null)
            ApplyPaint16(_content.Stroke!.Paint, strokeCov, region, acc, inverse, docBounds);
        return acc;
    }

    private static byte[]? BuildFillCoverage(List<Subpath> subpaths, RectI region)
    {
        var edges = new List<Edge>();
        foreach (var sp in subpaths)
            if (sp.Closed)
                AddClosedEdges(edges, sp.Points);
        if (edges.Count == 0)
            return null; // a bare line has no fill region
        var cov = new byte[region.Width * region.Height];
        ScanlineRasterizer.Rasterize(edges, region, FillRule.NonZero, cov);
        return cov;
    }

    private byte[]? BuildStrokeCoverage(
        ShapeStroke stroke,
        List<Subpath> subpaths,
        RectI region,
        Matrix3x2D device,
        double deviceScale
    )
    {
        double width = stroke.Width * deviceScale;
        if (width <= 0)
            return null;
        var dash = ScaleDash(stroke.DashPattern, deviceScale);
        double dashOffset = stroke.DashOffset * deviceScale;

        var edges = new List<Edge>();
        if (_content.Geometry is LineGeometry line)
        {
            ShapeStrokeBuilder.AddLineStroke(
                edges,
                device.Transform(line.Start),
                device.Transform(line.End),
                line.StartCap,
                line.EndCap,
                width,
                dash,
                dashOffset
            );
        }
        else
        {
            foreach (var sp in subpaths)
                if (sp.Closed)
                    ShapeStrokeBuilder.AddClosedStroke(
                        edges,
                        sp,
                        width,
                        stroke.Alignment,
                        dash,
                        dashOffset
                    );
        }
        if (edges.Count == 0)
            return null;
        var cov = new byte[region.Width * region.Height];
        ScanlineRasterizer.Rasterize(edges, region, FillRule.NonZero, cov);
        return cov;
    }

    private static void ApplyPaint8(
        PaintSpec paint,
        byte[] cov,
        RectI region,
        byte[] acc,
        Matrix3x2D inverse,
        RectD docBounds
    )
    {
        int rw = region.Width,
            rh = region.Height;
        if (paint is SolidPaint solid)
        {
            var color = solid.Color;
            for (int i = 0; i < rw * rh; i++)
            {
                int c = cov[i];
                if (c == 0)
                    continue;
                int sa = (c * color.A + 127) / 255;
                if (sa == 0)
                    continue;
                Over8(acc, i, color.R, color.G, color.B, sa);
            }
            return;
        }
        if (paint is GradientPaint grad)
        {
            var sampler = new GradientSampler(grad.Spec, grad.Placement, docBounds);
            bool dither = grad.Placement.Dither; // local accumulator is 8-bit
            for (int ly = 0; ly < rh; ly++)
            for (int lx = 0; lx < rw; lx++)
            {
                int i = ly * rw + lx;
                int c = cov[i];
                if (c == 0)
                    continue;
                int ax = region.X + lx,
                    ay = region.Y + ly;
                var doc = inverse.Transform(new PointD(ax + 0.5, ay + 0.5));
                sampler.Sample16(doc.X, doc.Y, out int r16, out int g16, out int b16, out int a16);
                int combinedA = (int)(((long)a16 * (c * 257) + 32767) / 65535);
                byte sa = GradientMath.Quantize8(combinedA, ax, ay, 3, dither);
                if (sa == 0)
                    continue;
                byte sr = GradientMath.Quantize8(r16, ax, ay, 0, dither);
                byte sg = GradientMath.Quantize8(g16, ax, ay, 1, dither);
                byte sb = GradientMath.Quantize8(b16, ax, ay, 2, dither);
                Over8(acc, i, sr, sg, sb, sa);
            }
        }
    }

    // 16-bit sibling of ApplyPaint8: gradient samples flow straight from Sample16 into the 16-bit
    // accumulator (no Quantize8, no dither — 16-bit output is never dithered), solid colors expand
    // losslessly (color*257).
    private static void ApplyPaint16(
        PaintSpec paint,
        byte[] cov,
        RectI region,
        ushort[] acc,
        Matrix3x2D inverse,
        RectD docBounds
    )
    {
        int rw = region.Width,
            rh = region.Height;
        if (paint is SolidPaint solid)
        {
            var color = solid.Color;
            int r16 = color.R * 257,
                g16 = color.G * 257,
                b16 = color.B * 257,
                colorA16 = color.A * 257;
            for (int i = 0; i < rw * rh; i++)
            {
                int c = cov[i];
                if (c == 0)
                    continue;
                int sa = (int)(((long)colorA16 * (c * 257) + 32767) / 65535);
                if (sa == 0)
                    continue;
                Over16(acc, i, r16, g16, b16, sa);
            }
            return;
        }
        if (paint is GradientPaint grad)
        {
            var sampler = new GradientSampler(grad.Spec, grad.Placement, docBounds);
            for (int ly = 0; ly < rh; ly++)
            for (int lx = 0; lx < rw; lx++)
            {
                int i = ly * rw + lx;
                int c = cov[i];
                if (c == 0)
                    continue;
                int ax = region.X + lx,
                    ay = region.Y + ly;
                var doc = inverse.Transform(new PointD(ax + 0.5, ay + 0.5));
                sampler.Sample16(doc.X, doc.Y, out int r16, out int g16, out int b16, out int a16);
                int sa = (int)(((long)a16 * (c * 257) + 32767) / 65535);
                if (sa == 0)
                    continue;
                Over16(acc, i, r16, g16, b16, sa);
            }
        }
    }

    // Integer straight (non-premultiplied) source-over of src onto the 8-bit accumulator pixel.
    private static void Over8(byte[] buf, int i, int sr, int sg, int sb, int sa)
    {
        int o = i * 4;
        int da = buf[o + 3];
        if (da == 0 || sa >= 255)
        {
            buf[o] = (byte)sr;
            buf[o + 1] = (byte)sg;
            buf[o + 2] = (byte)sb;
            buf[o + 3] = (byte)sa;
            return;
        }
        int comp = (da * (255 - sa) + 127) / 255; // dst weight after src
        int outA = sa + comp;
        if (outA > 255)
            outA = 255;
        if (outA == 0)
        {
            buf[o] = buf[o + 1] = buf[o + 2] = buf[o + 3] = 0;
            return;
        }
        int dr = buf[o],
            dg = buf[o + 1],
            db = buf[o + 2];
        buf[o] = (byte)((sr * sa + dr * comp + outA / 2) / outA);
        buf[o + 1] = (byte)((sg * sa + dg * comp + outA / 2) / outA);
        buf[o + 2] = (byte)((sb * sa + db * comp + outA / 2) / outA);
        buf[o + 3] = (byte)outA;
    }

    // Integer straight (non-premultiplied) source-over at 16-bit (ushort) scale. Long intermediates keep
    // the products in range: a channel*alpha term is up to 65535*65535 (~4.29e9), which overflows int32
    // (the same lesson as GradientSampler.Lerp16).
    private static void Over16(ushort[] buf, int i, int sr, int sg, int sb, int sa)
    {
        int o = i * 4;
        int da = buf[o + 3];
        if (da == 0 || sa >= 65535)
        {
            buf[o] = (ushort)sr;
            buf[o + 1] = (ushort)sg;
            buf[o + 2] = (ushort)sb;
            buf[o + 3] = (ushort)sa;
            return;
        }
        int comp = (int)(((long)da * (65535 - sa) + 32767) / 65535); // dst weight after src
        int outA = sa + comp;
        if (outA > 65535)
            outA = 65535;
        if (outA == 0)
        {
            buf[o] = buf[o + 1] = buf[o + 2] = buf[o + 3] = 0;
            return;
        }
        int dr = buf[o],
            dg = buf[o + 1],
            db = buf[o + 2];
        buf[o] = (ushort)(((long)sr * sa + (long)dr * comp + outA / 2) / outA);
        buf[o + 1] = (ushort)(((long)sg * sa + (long)dg * comp + outA / 2) / outA);
        buf[o + 2] = (ushort)(((long)sb * sa + (long)db * comp + outA / 2) / outA);
        buf[o + 3] = (ushort)outA;
    }

    private static void WriteToTarget8(SurfaceWriter target, RectI region, byte[] acc, int rw)
    {
        const int ts = TileFormat.TileSize;
        foreach (var tile in TileMath.TilesCovering(region))
        {
            var span = target.GetTileSpan(tile);
            int tileX0 = tile.X * ts,
                tileY0 = tile.Y * ts;
            int x0 = Math.Max(region.X, tileX0),
                x1 = Math.Min(region.Right, tileX0 + ts);
            int y0 = Math.Max(region.Y, tileY0),
                y1 = Math.Min(region.Bottom, tileY0 + ts);
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int o = ((y - region.Y) * rw + (x - region.X)) * 4;
                int r = acc[o],
                    g = acc[o + 1],
                    b = acc[o + 2],
                    a = acc[o + 3];
                int i = (y - tileY0) * ts + (x - tileX0);
                span[i * 4] = (byte)b;
                span[i * 4 + 1] = (byte)g;
                span[i * 4 + 2] = (byte)r;
                span[i * 4 + 3] = (byte)a;
            }
        }
    }

    private static void WriteToTarget16(SurfaceWriter target, RectI region, ushort[] acc, int rw)
    {
        const int ts = TileFormat.TileSize;
        foreach (var tile in TileMath.TilesCovering(region))
        {
            var span16 = MemoryMarshal.Cast<byte, ushort>(target.GetTileSpan(tile));
            int tileX0 = tile.X * ts,
                tileY0 = tile.Y * ts;
            int x0 = Math.Max(region.X, tileX0),
                x1 = Math.Min(region.Right, tileX0 + ts);
            int y0 = Math.Max(region.Y, tileY0),
                y1 = Math.Min(region.Bottom, tileY0 + ts);
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int o = ((y - region.Y) * rw + (x - region.X)) * 4;
                int r = acc[o],
                    g = acc[o + 1],
                    b = acc[o + 2],
                    a = acc[o + 3];
                int i = (y - tileY0) * ts + (x - tileX0);
                span16[i * 4] = (ushort)b;
                span16[i * 4 + 1] = (ushort)g;
                span16[i * 4 + 2] = (ushort)r;
                span16[i * 4 + 3] = (ushort)a;
            }
        }
    }

    // Dense region-local siblings of WriteToTarget: the RGBA accumulator to straight BGRA at the target
    // depth, row-major over the region. Same channel order as the tile writer, so a composited shape is
    // byte-identical to the SurfaceWriter path.
    private static void WriteBuffer8(Span<byte> dest, RectI region, byte[] acc)
    {
        int n = region.Width * region.Height;
        for (int i = 0; i < n; i++)
        {
            dest[i * 4] = acc[i * 4 + 2]; // B
            dest[i * 4 + 1] = acc[i * 4 + 1]; // G
            dest[i * 4 + 2] = acc[i * 4]; // R
            dest[i * 4 + 3] = acc[i * 4 + 3]; // A
        }
    }

    private static void WriteBuffer16(Span<byte> dest, RectI region, ushort[] acc)
    {
        var d = MemoryMarshal.Cast<byte, ushort>(dest);
        int n = region.Width * region.Height;
        for (int i = 0; i < n; i++)
        {
            d[i * 4] = acc[i * 4 + 2]; // B
            d[i * 4 + 1] = acc[i * 4 + 1]; // G
            d[i * 4 + 2] = acc[i * 4]; // R
            d[i * 4 + 3] = acc[i * 4 + 3]; // A
        }
    }

    private static void AddClosedEdges(List<Edge> edges, List<PointD> pts)
    {
        int n = pts.Count;
        for (int i = 0; i < n; i++)
            edges.Add(new Edge(pts[i], pts[(i + 1) % n]));
    }

    private static ImmutableArray<double> ScaleDash(ImmutableArray<double> dash, double scale)
    {
        if (dash.IsDefaultOrEmpty || Math.Abs(scale - 1.0) < 1e-12)
            return dash;
        var b = ImmutableArray.CreateBuilder<double>(dash.Length);
        for (int i = 0; i < dash.Length; i++)
            b.Add(dash[i] * scale);
        return b.MoveToImmutable();
    }

    // Document-space geometry bounds (pre-transform), the axis frame BoundsRelative gradients resolve into.
    private RectD GeometryBounds() =>
        _content.Geometry switch
        {
            RectangleGeometry r => r.Rect,
            EllipseGeometry e => e.Rect,
            LineGeometry l => LineBounds(l.Start, l.End),
            _ => default,
        };

    private RectD ComputeBounds()
    {
        var g = GeometryBounds();
        double inflate = 0;
        if (_content.Stroke is { } s)
        {
            double w = s.Width;
            inflate = s.Alignment switch
            {
                StrokeAlignment.Outside => w,
                StrokeAlignment.Inside => 0,
                _ => w / 2,
            };
            if (_content.Geometry is LineGeometry ln)
            {
                inflate = Math.Max(inflate, ArrowReach(ln.StartCap, w));
                inflate = Math.Max(inflate, ArrowReach(ln.EndCap, w));
            }
        }
        var infl = new RectD(
            g.X - inflate,
            g.Y - inflate,
            g.Width + 2 * inflate,
            g.Height + 2 * inflate
        );
        return TransformBounds(infl, _content.Transform);
    }

    private static double ArrowReach(ArrowheadSpec spec, double width) =>
        spec.Kind == ArrowheadKind.None
            ? 0
            : Math.Max(spec.LengthFactor, spec.WidthFactor / 2.0) * width;

    private static RectD LineBounds(PointD a, PointD b)
    {
        double x = Math.Min(a.X, b.X),
            y = Math.Min(a.Y, b.Y);
        return new RectD(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    private static RectD TransformBounds(RectD r, Matrix3x2D m)
    {
        Span<PointD> corners =
        [
            m.Transform(new PointD(r.X, r.Y)),
            m.Transform(new PointD(r.X + r.Width, r.Y)),
            m.Transform(new PointD(r.X + r.Width, r.Y + r.Height)),
            m.Transform(new PointD(r.X, r.Y + r.Height)),
        ];
        double minX = corners[0].X,
            minY = corners[0].Y,
            maxX = corners[0].X,
            maxY = corners[0].Y;
        for (int i = 1; i < 4; i++)
        {
            minX = Math.Min(minX, corners[i].X);
            minY = Math.Min(minY, corners[i].Y);
            maxX = Math.Max(maxX, corners[i].X);
            maxY = Math.Max(maxY, corners[i].Y);
        }
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }
}
