using System.Buffers.Binary;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Renders any document region through the develop geometry (spec §3.3): the source box behind the
/// region is developed, then copied when the map is exact and resampled otherwise (D117). The preview
/// provider and the bake both call this, so a 100% preview and a bake agree pixel for pixel.
/// <para>The resampling is the editor's: <see cref="ResampleKernels.BuildWeights"/> at the destination
/// pixel centre, premultiplied accumulation, <see cref="Resampler.Resolve"/>. Taps outside the source
/// contribute nothing, so the photograph's edge fades exactly as an editor rotation's does.</para>
/// </summary>
internal static class DevelopRegionRenderer
{
    internal static void Render(
        CompiledDevelopPlan plan,
        IDevelopLevelSource source,
        CoarseResult? coarse,
        DevelopGeometry geometry,
        RectD frame,
        int level,
        RectI region,
        Span<byte> dst,
        int dstStride,
        PlanePool pool,
        CancellationToken ct
    )
    {
        int bpp = source.Format.BytesPerPixel;
        for (int j = 0; j < region.Height; j++)
            dst.Slice(j * dstStride, region.Width * bpp).Clear();

        var inverse = geometry.ToDocumentAtLevel(source.Size, level).Invert();
        bool exact = geometry.IsExactAt(source.Size, level);
        var domain = new RectI(
            0,
            0,
            CoarseLevel.CeilShift(source.Size.Width, level),
            CoarseLevel.CeilShift(source.Size.Height, level)
        );
        var box = SourceBox(inverse, region, exact ? 0 : 3, domain);
        if (box.IsEmpty)
            return;

        var placement = new VignettePlacement(level, geometry.ToDocument(source.Size), frame);
        var developed = new byte[box.Width * box.Height * bpp];
        Develop(plan, source, coarse, level, box, developed, pool, placement, ct);

        if (exact)
            Copy(inverse, region, box, developed, bpp, dst, dstStride);
        else
            Resample(
                inverse,
                region,
                box,
                developed,
                source.Format.Depth == PixelDepth.Unorm16,
                level == 0 ? ResampleFilter.Bicubic : ResampleFilter.Bilinear,
                dst,
                dstStride,
                ct
            );
    }

    // The source pixels whose centres the region's pixel centres can reach, plus the kernel's support.
    private static RectI SourceBox(Matrix3x2D inverse, RectI region, int support, RectI domain)
    {
        var p0 = inverse.Transform(new PointD(region.X, region.Y));
        var p1 = inverse.Transform(new PointD(region.Right, region.Y));
        var p2 = inverse.Transform(new PointD(region.Right, region.Bottom));
        var p3 = inverse.Transform(new PointD(region.X, region.Bottom));
        double minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        double minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        double maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        double maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
        int x0 = (int)Math.Floor(minX + 1e-9) - support,
            y0 = (int)Math.Floor(minY + 1e-9) - support;
        int x1 = (int)Math.Ceiling(maxX - 1e-9) + support,
            y1 = (int)Math.Ceiling(maxY - 1e-9) + support;
        return RectI.Intersect(new RectI(x0, y0, x1 - x0, y1 - y0), domain);
    }

    private static void Develop(
        CompiledDevelopPlan plan,
        IDevelopLevelSource source,
        CoarseResult? coarse,
        int level,
        RectI box,
        byte[] developed,
        PlanePool pool,
        VignettePlacement placement,
        CancellationToken ct
    )
    {
        int bpp = source.Format.BytesPerPixel;
        int stride = box.Width * bpp;
        if (plan.HasSpatial)
        {
            SpatialTileRenderer.RenderRegion(
                plan,
                source,
                coarse,
                level,
                box,
                developed,
                stride,
                pool,
                ct,
                placement: placement
            );
            return;
        }
        using var pixels = new LevelPixels(source, level, ct);
        var row = new byte[stride];
        for (int j = 0; j < box.Height; j++)
        {
            ct.ThrowIfCancellationRequested();
            for (int i = 0; i < box.Width; i++)
                pixels.Pixel(box.X + i, box.Y + j).CopyTo(row.AsSpan(i * bpp, bpp));
            plan.ProcessRow(row, developed.AsSpan(j * stride, stride), placement, box.X, box.Y + j);
        }
    }

    private static void Copy(
        Matrix3x2D inverse,
        RectI region,
        RectI box,
        byte[] developed,
        int bpp,
        Span<byte> dst,
        int dstStride
    )
    {
        for (int j = 0; j < region.Height; j++)
        for (int i = 0; i < region.Width; i++)
        {
            var s = inverse.Transform(new PointD(region.X + i + 0.5, region.Y + j + 0.5));
            int sx = (int)Math.Floor(s.X),
                sy = (int)Math.Floor(s.Y);
            if (sx < box.X || sx >= box.Right || sy < box.Y || sy >= box.Bottom)
                continue;
            developed
                .AsSpan(((sy - box.Y) * box.Width + (sx - box.X)) * bpp, bpp)
                .CopyTo(dst.Slice(j * dstStride + i * bpp, bpp));
        }
    }

    private static void Resample(
        Matrix3x2D inverse,
        RectI region,
        RectI box,
        byte[] developed,
        bool is16,
        ResampleFilter filter,
        Span<byte> dst,
        int dstStride,
        CancellationToken ct
    )
    {
        int bpp = is16 ? 8 : 4;
        int maxVal = is16 ? 65535 : 255;
        double invMax = 1.0 / maxVal;
        // The editor's own scale rule (Resampler.ResampleDirect), so a straighten's weights match its.
        double scaleX = Math.Max(
                1.0,
                Math.Sqrt(inverse.M11 * inverse.M11 + inverse.M21 * inverse.M21)
            ),
            scaleY = Math.Max(
                1.0,
                Math.Sqrt(inverse.M12 * inverse.M12 + inverse.M22 * inverse.M22)
            );
        var wx = new double[Resampler.MaxCount(filter, scaleX)];
        var wy = new double[Resampler.MaxCount(filter, scaleY)];
        for (int j = 0; j < region.Height; j++)
        {
            ct.ThrowIfCancellationRequested();
            for (int i = 0; i < region.Width; i++)
            {
                var sp = inverse.Transform(new PointD(region.X + i + 0.5, region.Y + j + 0.5));
                var (sx0, countX) = ResampleKernels.BuildWeights(filter, sp.X - 0.5, scaleX, wx);
                var (sy0, countY) = ResampleKernels.BuildWeights(filter, sp.Y - 0.5, scaleY, wy);
                double accR = 0,
                    accG = 0,
                    accB = 0,
                    accA = 0;
                for (int v = 0; v < countY; v++)
                {
                    int iy = sy0 + v;
                    if (iy < box.Y || iy >= box.Bottom)
                        continue;
                    for (int u = 0; u < countX; u++)
                    {
                        int ix = sx0 + u;
                        if (ix < box.X || ix >= box.Right)
                            continue;
                        Read(
                            developed,
                            ((iy - box.Y) * box.Width + (ix - box.X)) * bpp,
                            is16,
                            out int r,
                            out int g,
                            out int b,
                            out int a
                        );
                        double w = wy[v] * wx[u];
                        double an = a * invMax;
                        accR += w * r * an;
                        accG += w * g * an;
                        accB += w * b * an;
                        accA += w * a;
                    }
                }
                var (pr, pg, pb, pa) = Resampler.Resolve(accR, accG, accB, accA, maxVal);
                Write(dst.Slice(j * dstStride + i * bpp, bpp), is16, pr, pg, pb, pa);
            }
        }
    }

    private static void Read(
        byte[] pixels,
        int offset,
        bool is16,
        out int r,
        out int g,
        out int b,
        out int a
    )
    {
        if (!is16)
        {
            b = pixels[offset];
            g = pixels[offset + 1];
            r = pixels[offset + 2];
            a = pixels[offset + 3];
            return;
        }
        var p = pixels.AsSpan(offset, 8);
        b = BinaryPrimitives.ReadUInt16LittleEndian(p);
        g = BinaryPrimitives.ReadUInt16LittleEndian(p[2..]);
        r = BinaryPrimitives.ReadUInt16LittleEndian(p[4..]);
        a = BinaryPrimitives.ReadUInt16LittleEndian(p[6..]);
    }

    private static void Write(Span<byte> target, bool is16, int r, int g, int b, int a)
    {
        if (!is16)
        {
            target[0] = (byte)b;
            target[1] = (byte)g;
            target[2] = (byte)r;
            target[3] = (byte)a;
            return;
        }
        BinaryPrimitives.WriteUInt16LittleEndian(target, (ushort)b);
        BinaryPrimitives.WriteUInt16LittleEndian(target[2..], (ushort)g);
        BinaryPrimitives.WriteUInt16LittleEndian(target[4..], (ushort)r);
        BinaryPrimitives.WriteUInt16LittleEndian(target[6..], (ushort)a);
    }
}
