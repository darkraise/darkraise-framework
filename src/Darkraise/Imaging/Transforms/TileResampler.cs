using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Transforms;

// The parameterization every geometric transform maps through. Affine and Perspective are realized; the
// Displacement case (doc 08) is a later seam. The Perspective case's projective math (H⁻¹ application,
// horizon divide-guard, position-dependent per-tile Jacobian) lives in HomographySampler (task X9).
public abstract record TransformModel
{
    private protected TransformModel() { }

    public static TransformModel Affine(in Matrix3x2D matrix) => new AffineTransform(matrix);

    // Projective (4-point homography) map. Inverse-mapping and per-tile Jacobian minification are handled
    // by HomographySampler; PerspectiveTransform lives there so all projective math stays in one file.
    public static TransformModel Perspective(in Homography homography) => new PerspectiveTransform(homography);

    // The dest→source model (M⁻¹ for affine): its Map takes a destination point to source space.
    internal abstract TransformModel Inverse();

    internal abstract PointD Map(PointD point);

    // Per-axis magnitude of the linear part: source-space span of one destination axis unit.
    internal abstract (double X, double Y) SourceAxisScale();

    // True when the map is an axis-aligned scale (+translation): eligible for the separable two-pass.
    internal abstract bool IsPureAxisAlignedScale();
}

internal sealed record AffineTransform(Matrix3x2D Matrix) : TransformModel
{
    internal override TransformModel Inverse() => new AffineTransform(Matrix.Invert());

    internal override PointD Map(PointD point) => Matrix.Transform(point);

    internal override (double X, double Y) SourceAxisScale() =>
        (
            Math.Sqrt(Matrix.M11 * Matrix.M11 + Matrix.M21 * Matrix.M21),
            Math.Sqrt(Matrix.M12 * Matrix.M12 + Matrix.M22 * Matrix.M22)
        );

    internal override bool IsPureAxisAlignedScale() => Math.Abs(Matrix.M12) < 1e-9 && Math.Abs(Matrix.M21) < 1e-9;
}

internal enum ResampleStrategy : byte
{
    Auto,
    DirectSampling,
    SeparableTwoPass,
}

// The edges of a surface that are the picture's own, so that nothing, not transparency, lies beyond them.
[Flags]
internal enum PictureEdges : byte
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
    All = Left | Top | Right | Bottom,
}

// Inverse-mapping resampler: the shared CPU reference for every Stage 4 transform. Filters in
// premultiplied space for straight-alpha correctness, widens support by the local Jacobian on
// minification, and routes pure axis-aligned scale through a separable two-pass (doc 08).
internal static class TileResampler
{
    internal delegate (int R, int G, int B, int A) PixelSampler(int destX, int destY);

    internal static TileSurface Resample(
        TileSurface source,
        TransformModel model,
        ResampleFilter filter,
        RectI destBounds,
        TileStore store,
        out TileDeltaSet delta,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default
    ) => Resample(source, model, filter, destBounds, store, ResampleStrategy.Auto, out delta, progress, ct);

    // A pure scale of the whole surface onto the whole of destBounds; the given edges stay as opaque as the source's.
    internal static TileSurface Scale(
        TileSurface source,
        Matrix3x2D scale,
        ResampleFilter filter,
        RectI destBounds,
        TileStore store,
        PictureEdges edges,
        out TileDeltaSet delta,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default
    ) =>
        Resample(
            source,
            TransformModel.Affine(scale),
            filter,
            destBounds,
            store,
            ResampleStrategy.Auto,
            edges,
            wholeSurface: true,
            out delta,
            progress,
            ct
        );

    internal static TileSurface Resample(
        TileSurface source,
        TransformModel model,
        ResampleFilter filter,
        RectI destBounds,
        TileStore store,
        ResampleStrategy strategy,
        out TileDeltaSet delta,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default
    ) => Resample(source, model, filter, destBounds, store, strategy, PictureEdges.None, false, out delta, progress, ct);

    private static TileSurface Resample(
        TileSurface source,
        TransformModel model,
        ResampleFilter filter,
        RectI destBounds,
        TileStore store,
        ResampleStrategy strategy,
        PictureEdges edges,
        bool wholeSurface,
        out TileDeltaSet delta,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        var destSize = new SizeI(Math.Max(0, destBounds.Width), Math.Max(0, destBounds.Height));
        var dest = TileSurface.CreateUniform(destSize, source.Format, 0ul, store);
        using var writer = new SurfaceWriter(dest, store);
        if (!destBounds.IsEmpty)
        {
            var inv = model.Inverse();
            var src = new SourceTileCache(source);
            int maxVal = source.Format.Depth == PixelDepth.Unorm16 ? 65535 : 255;
            bool canSeparable = filter != ResampleFilter.Nearest && model.IsPureAxisAlignedScale() && inv is AffineTransform;
            bool separable = strategy switch
            {
                ResampleStrategy.DirectSampling => false,
                ResampleStrategy.SeparableTwoPass => canSeparable,
                _ => canSeparable,
            };
            if (inv is PerspectiveTransform perspectiveInv)
                HomographySampler.ResamplePerspective(
                    src,
                    perspectiveInv,
                    filter,
                    destBounds,
                    dest,
                    writer,
                    maxVal,
                    progress,
                    ct
                );
            else if (separable)
                ResampleSeparable(
                    source,
                    src,
                    (AffineTransform)inv,
                    filter,
                    destBounds,
                    dest,
                    writer,
                    maxVal,
                    edges,
                    progress,
                    ct
                );
            else
                ResampleDirect(
                    src,
                    inv,
                    filter,
                    destBounds,
                    dest,
                    writer,
                    maxVal,
                    wholeSurface ? source.Size : null,
                    progress,
                    ct
                );
        }
        return writer.Complete(out delta);
    }

    // An odd side at half size is rounded up, and the centre of its last pixel then falls exactly on the surface's edge.
    private static bool OnFarEdge(double position, int length) => Math.Abs(position - length) < 1e-6;

    private static void ResampleDirect(
        SourceTileCache src,
        TransformModel inv,
        ResampleFilter filter,
        RectI destBounds,
        TileSurface dest,
        SurfaceWriter writer,
        int maxVal,
        SizeI? scaled,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        var (axisX, axisY) = inv.SourceAxisScale();
        double scaleX = Math.Max(1.0, axisX),
            scaleY = Math.Max(1.0, axisY);
        double invMax = 1.0 / maxVal;
        var wx = new double[MaxCount(filter, scaleX)];
        var wy = new double[MaxCount(filter, scaleY)];

        PixelSampler sampler = (dx, dy) =>
        {
            var sp = inv.Map(new PointD(destBounds.X + dx + 0.5, destBounds.Y + dy + 0.5));
            if (filter == ResampleFilter.Nearest)
            {
                int nx = (int)Math.Floor(sp.X),
                    ny = (int)Math.Floor(sp.Y);
                if (scaled is { } size)
                {
                    nx = OnFarEdge(sp.X, size.Width) ? size.Width - 1 : nx;
                    ny = OnFarEdge(sp.Y, size.Height) ? size.Height - 1 : ny;
                }
                return src.TryRead(nx, ny, out int r, out int g, out int b, out int a) ? (r, g, b, a) : (0, 0, 0, 0);
            }
            var (sx0, cntX) = ResampleKernels.BuildWeights(filter, sp.X - 0.5, scaleX, wx);
            var (sy0, cntY) = ResampleKernels.BuildWeights(filter, sp.Y - 0.5, scaleY, wy);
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
                    if (!src.TryRead(sx0 + i, iy, out int r, out int g, out int b, out int a))
                        continue;
                    double w = wyj * wx[i];
                    double an = a * invMax;
                    accR += w * r * an;
                    accG += w * g * an;
                    accB += w * b * an;
                    accA += w * a;
                }
            }
            return Resolve(accR, accG, accB, accA, maxVal);
        };
        WriteTiles(writer, dest, sampler, progress, ct);
    }

    private static void ResampleSeparable(
        TileSurface source,
        SourceTileCache src,
        AffineTransform inv,
        ResampleFilter filter,
        RectI destBounds,
        TileSurface dest,
        SurfaceWriter writer,
        int maxVal,
        PictureEdges edges,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        var m = inv.Matrix;
        int destW = destBounds.Width,
            destH = destBounds.Height,
            srcH = source.Size.Height;
        double scaleX = Math.Max(1.0, Math.Abs(m.M11)),
            scaleY = Math.Max(1.0, Math.Abs(m.M22));
        int maxCountX = MaxCount(filter, scaleX),
            maxCountY = MaxCount(filter, scaleY);
        double invMax = 1.0 / maxVal;

        var wxFlat = new double[destW * maxCountX];
        var sxStart = new int[destW];
        var sxCount = new int[destW];
        var wxTmp = new double[maxCountX];
        for (int dx = 0; dx < destW; dx++)
        {
            double cx = m.M11 * (destBounds.X + dx + 0.5) + m.Tx - 0.5;
            var (s0, c) = ResampleKernels.BuildWeights(filter, cx, scaleX, wxTmp);
            ResampleKernels.KeepInside(
                wxTmp.AsSpan(0, c),
                s0,
                source.Size.Width,
                edges.HasFlag(PictureEdges.Left),
                edges.HasFlag(PictureEdges.Right)
            );
            sxStart[dx] = s0;
            sxCount[dx] = c;
            for (int k = 0; k < c; k++)
                wxFlat[dx * maxCountX + k] = wxTmp[k];
        }

        // Pass 1 (horizontal): premultiplied float intermediate, one row per source row.
        var inter = new float[destW * srcH * 4];
        for (int sy = 0; sy < srcH; sy++)
        {
            ct.ThrowIfCancellationRequested();
            for (int dx = 0; dx < destW; dx++)
            {
                double accR = 0,
                    accG = 0,
                    accB = 0,
                    accA = 0;
                int start = sxStart[dx],
                    c = sxCount[dx],
                    baseW = dx * maxCountX;
                for (int k = 0; k < c; k++)
                {
                    if (!src.TryRead(start + k, sy, out int r, out int g, out int b, out int a))
                        continue;
                    double w = wxFlat[baseW + k];
                    double an = a * invMax;
                    accR += w * r * an;
                    accG += w * g * an;
                    accB += w * b * an;
                    accA += w * a;
                }
                int p = (sy * destW + dx) * 4;
                inter[p] = (float)accR;
                inter[p + 1] = (float)accG;
                inter[p + 2] = (float)accB;
                inter[p + 3] = (float)accA;
            }
        }

        var wyFlat = new double[destH * maxCountY];
        var syStart = new int[destH];
        var syCount = new int[destH];
        var wyTmp = new double[maxCountY];
        for (int dy = 0; dy < destH; dy++)
        {
            double cy = m.M22 * (destBounds.Y + dy + 0.5) + m.Ty - 0.5;
            var (s0, c) = ResampleKernels.BuildWeights(filter, cy, scaleY, wyTmp);
            ResampleKernels.KeepInside(
                wyTmp.AsSpan(0, c),
                s0,
                srcH,
                edges.HasFlag(PictureEdges.Top),
                edges.HasFlag(PictureEdges.Bottom)
            );
            syStart[dy] = s0;
            syCount[dy] = c;
            for (int k = 0; k < c; k++)
                wyFlat[dy * maxCountY + k] = wyTmp[k];
        }

        // Pass 2 (vertical): filter the premultiplied intermediate, then un-premultiply at store.
        PixelSampler sampler = (dx, dy) =>
        {
            double accR = 0,
                accG = 0,
                accB = 0,
                accA = 0;
            int start = syStart[dy],
                c = syCount[dy],
                baseW = dy * maxCountY;
            for (int k = 0; k < c; k++)
            {
                int iy = start + k;
                if ((uint)iy >= (uint)srcH)
                    continue;
                double w = wyFlat[baseW + k];
                int p = (iy * destW + dx) * 4;
                accR += w * inter[p];
                accG += w * inter[p + 1];
                accB += w * inter[p + 2];
                accA += w * inter[p + 3];
            }
            return Resolve(accR, accG, accB, accA, maxVal);
        };
        WriteTiles(writer, dest, sampler, progress, ct);
    }

    // onTileBegin, when supplied, fires once per tile with (baseX, baseY, cols, rows) BEFORE that tile's
    // pixels are sampled — the hook a position-dependent sampler (homography) uses to re-estimate its
    // per-tile Jacobian at the tile center. Affine passes null, so its behavior is byte-for-byte unchanged.
    internal static void WriteTiles(
        SurfaceWriter writer,
        TileSurface dest,
        PixelSampler sample,
        IProgress<OperationProgress>? progress,
        CancellationToken ct,
        Action<int, int, int, int>? onTileBegin = null
    )
    {
        int w = dest.Size.Width,
            h = dest.Size.Height,
            bpp = dest.Format.BytesPerPixel;
        bool wide = dest.Format.Depth == PixelDepth.Unorm16;
        bool alpha = dest.Format.Channels == TileChannels.Alpha;
        var (tilesX, tilesY) = TileMath.TileCount(dest.Size);
        int total = Math.Max(1, tilesX * tilesY),
            done = 0;
        var scratch = new byte[dest.Format.BytesPerTile];
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            ct.ThrowIfCancellationRequested();
            Array.Clear(scratch);
            bool any = false;
            int baseX = tx * TileFormat.TileSize,
                baseY = ty * TileFormat.TileSize;
            int cols = Math.Min(TileFormat.TileSize, w - baseX),
                rows = Math.Min(TileFormat.TileSize, h - baseY);
            onTileBegin?.Invoke(baseX, baseY, cols, rows);
            for (int py = 0; py < rows; py++)
            for (int px = 0; px < cols; px++)
            {
                var (r, g, b, a) = sample(baseX + px, baseY + py);
                if ((r | g | b | a) == 0)
                    continue;
                any = true;
                int i = (py * TileFormat.TileSize + px) * bpp;
                if (alpha)
                {
                    // Single-channel (Alpha8) mask surface: coverage rides the a lane (r=g=b=0),
                    // so store it alone. Premultiply is a no-op with no color to divide out.
                    if (wide)
                        WriteU16(scratch, i, a);
                    else
                        scratch[i] = (byte)a;
                }
                else if (wide)
                {
                    WriteU16(scratch, i, b);
                    WriteU16(scratch, i + 2, g);
                    WriteU16(scratch, i + 4, r);
                    WriteU16(scratch, i + 6, a);
                }
                else
                {
                    scratch[i] = (byte)b;
                    scratch[i + 1] = (byte)g;
                    scratch[i + 2] = (byte)r;
                    scratch[i + 3] = (byte)a;
                }
            }
            if (any)
                scratch.CopyTo(writer.GetTileSpan(new TileIndex(tx, ty)));
            done++;
            progress?.Report(new OperationProgress((double)done / total, "Resampling"));
        }
    }

    private static void WriteU16(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value & 0xFF);
        buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
    }

    internal static int MaxCount(ResampleFilter filter, double scale) =>
        (int)Math.Ceiling(2 * ResampleKernels.Radius(filter) * scale) + 2;

    // Un-premultiply the accumulated premultiplied color, round to nearest, clamp. A resolved alpha
    // at or below zero (fully uncovered, or a negative-lobe undershoot) yields a transparent pixel,
    // which also guards the division.
    internal static (int R, int G, int B, int A) Resolve(double pr, double pg, double pb, double pa, int maxVal)
    {
        int ia = (int)Math.Round(pa, MidpointRounding.AwayFromZero);
        if (ia <= 0)
            return (0, 0, 0, 0);
        if (ia > maxVal)
            ia = maxVal;
        double k = maxVal / pa;
        return (
            Clamp((int)Math.Round(pr * k, MidpointRounding.AwayFromZero), maxVal),
            Clamp((int)Math.Round(pg * k, MidpointRounding.AwayFromZero), maxVal),
            Clamp((int)Math.Round(pb * k, MidpointRounding.AwayFromZero), maxVal),
            ia
        );
    }

    private static int Clamp(int v, int max) =>
        v < 0 ? 0
        : v > max ? max
        : v;

    // On-demand random access to source pixels with a per-tile byte cache; leases are copied and
    // released immediately, so no source buffer stays pinned across the operation.
    internal sealed class SourceTileCache
    {
        private readonly TileSurface _surface;
        private readonly Dictionary<TileIndex, byte[]> _tiles = new();
        private readonly int _width,
            _height,
            _bpp;
        private readonly bool _wide;
        private readonly bool _alpha;

        internal SourceTileCache(TileSurface surface)
        {
            _surface = surface;
            _width = surface.Size.Width;
            _height = surface.Size.Height;
            _bpp = surface.Format.BytesPerPixel;
            _wide = surface.Format.Depth == PixelDepth.Unorm16;
            _alpha = surface.Format.Channels == TileChannels.Alpha;
        }

        internal bool TryRead(int x, int y, out int r, out int g, out int b, out int a)
        {
            if ((uint)x >= (uint)_width || (uint)y >= (uint)_height)
            {
                r = g = b = a = 0;
                return false;
            }
            var ti = new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize);
            if (!_tiles.TryGetValue(ti, out var data))
            {
                // A uniform tile decodes straight from its packed value — no store lease and no
                // materialization, so a store-less uniform source (e.g. a CreateUniform mask) reads.
                if (_surface.TryGetUniform(ti, out ulong uniform))
                {
                    DecodeUniform(uniform, out r, out g, out b, out a);
                    return true;
                }
                using var lease = _surface.ReadTile(ti);
                data = lease.Pixels.ToArray();
                _tiles[ti] = data;
            }
            int lx = x % TileFormat.TileSize,
                ly = y % TileFormat.TileSize;
            int i = (ly * TileFormat.TileSize + lx) * _bpp;
            if (_alpha)
            {
                // Single-channel (Alpha8) mask: coverage is the only lane. Feed it as a with
                // r=g=b=0 so the premultiplied accumulate filters coverage linearly and Resolve
                // leaves color at zero.
                r = g = b = 0;
                a = _wide ? data[i] | (data[i + 1] << 8) : data[i];
            }
            else if (_wide)
            {
                b = data[i] | (data[i + 1] << 8);
                g = data[i + 2] | (data[i + 3] << 8);
                r = data[i + 4] | (data[i + 5] << 8);
                a = data[i + 6] | (data[i + 7] << 8);
            }
            else
            {
                b = data[i];
                g = data[i + 1];
                r = data[i + 2];
                a = data[i + 3];
            }
            return true;
        }

        // Unpacks a uniform tile's value the same way FillUniform lays it out: B,G,R,A from the low
        // bytes (little-endian), or coverage alone for a single-channel Alpha surface.
        private void DecodeUniform(ulong v, out int r, out int g, out int b, out int a)
        {
            if (_alpha)
            {
                r = g = b = 0;
                a = _wide ? (int)(v & 0xFFFF) : (int)(v & 0xFF);
            }
            else if (_wide)
            {
                b = (int)(v & 0xFFFF);
                g = (int)((v >> 16) & 0xFFFF);
                r = (int)((v >> 32) & 0xFFFF);
                a = (int)((v >> 48) & 0xFFFF);
            }
            else
            {
                b = (int)(v & 0xFF);
                g = (int)((v >> 8) & 0xFF);
                r = (int)((v >> 16) & 0xFF);
                a = (int)((v >> 24) & 0xFF);
            }
        }
    }
}
