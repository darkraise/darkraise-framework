using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Transforms;

public sealed class ResampleKernelTests
{
    private static TileStore NewStore() => TileStore.CreateForTests(256L * 1024 * 1024);

    [Fact]
    public void StraightAlpha_Rotated_HasNoColorBleed()
    {
        var store = NewStore();
        var src = Build8(
            new SizeI(128, 128),
            (x, y) => x >= 32 && x < 96 && y >= 32 && y < 96 ? (255, 0, 0, 255) : (0, 0, 0, 0),
            store,
            out var srcDelta
        );

        var rot = TileResampler.Resample(
            src,
            TransformModel.Affine(Matrix3x2D.Rotation(Math.PI / 6, new PointD(64, 64))),
            ResampleFilter.Bilinear,
            new RectI(0, 0, 128, 128),
            store,
            out var rotDelta,
            ct: TestContext.Current.CancellationToken
        );

        int partial = 0;
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++)
        {
            var (r, g, b, a) = ReadRgba(rot, x, y);
            if (a > 0)
            {
                // Premultiplied filtering keeps pure red pure at partially covered edges;
                // straight-alpha filtering would darken R toward the transparent black.
                Assert.True(r >= 250, $"dark fringe at ({x},{y}): R={r} A={a}");
                Assert.True(g <= 5 && b <= 5, $"color bleed at ({x},{y}): G={g} B={b}");
            }
            if (a > 0 && a < 255)
                partial++;
        }
        Assert.True(partial > 0, "rotation should produce antialiased partial-alpha edge pixels");

        Cleanup(rotDelta, srcDelta);
    }

    [Fact]
    public void PureScale_SeparableTwoPass_MatchesDirectWithinTolerance()
    {
        var spec = VerificationAssets.Locate().Tolerances.For("transforms", "scale-half", BitDepth.Eight);
        var store = NewStore();
        var src = Build8(new SizeI(128, 128), (x, y) => (32 + x, 32 + y, 128, 255), store, out var srcDelta);
        var model = TransformModel.Affine(Matrix3x2D.Scale(0.5, 0.5));
        var dest = new RectI(0, 0, 64, 64);

        var sep = TileResampler.Resample(
            src,
            model,
            ResampleFilter.Lanczos3,
            dest,
            store,
            ResampleStrategy.SeparableTwoPass,
            out var sepDelta,
            ct: TestContext.Current.CancellationToken
        );
        var direct = TileResampler.Resample(
            src,
            model,
            ResampleFilter.Lanczos3,
            dest,
            store,
            ResampleStrategy.DirectSampling,
            out var directDelta,
            ct: TestContext.Current.CancellationToken
        );

        var sepBuf = ToPixelBuffer(sep, BitDepth.Eight);
        var directBuf = ToPixelBuffer(direct, BitDepth.Eight);
        var diff = ImageCompare.Diff(sepBuf, directBuf, spec);

        Assert.True(diff.Pass, $"separable vs direct max={diff.MaxDelta} mean={diff.MeanDelta}");
        Cleanup(sepDelta, directDelta, srcDelta);
    }

    [Fact]
    public void RotateThenInverseRotate_ApproximatesIdentityInInterior()
    {
        var store = NewStore();
        var src = Build8(new SizeI(128, 128), (x, y) => (64 + x / 2, 64 + y / 2, 100, 255), store, out var srcDelta);
        var center = new PointD(64, 64);
        double theta = Math.PI / 12; // 15°
        var bounds = new RectI(0, 0, 128, 128);

        var temp = TileResampler.Resample(
            src,
            TransformModel.Affine(Matrix3x2D.Rotation(theta, center)),
            ResampleFilter.Bilinear,
            bounds,
            store,
            out var tempDelta,
            ct: TestContext.Current.CancellationToken
        );
        var back = TileResampler.Resample(
            temp,
            TransformModel.Affine(Matrix3x2D.Rotation(-theta, center)),
            ResampleFilter.Bilinear,
            bounds,
            store,
            out var backDelta,
            ct: TestContext.Current.CancellationToken
        );

        int maxDelta = 0;
        for (int y = 24; y < 104; y++)
        for (int x = 24; x < 104; x++)
        {
            var (r0, g0, b0, a0) = ReadRgba(src, x, y);
            var (r1, g1, b1, a1) = ReadRgba(back, x, y);
            maxDelta = Math.Max(maxDelta, Math.Abs(r0 - r1));
            maxDelta = Math.Max(maxDelta, Math.Abs(g0 - g1));
            maxDelta = Math.Max(maxDelta, Math.Abs(b0 - b1));
            maxDelta = Math.Max(maxDelta, Math.Abs(a0 - a1));
        }
        Assert.True(maxDelta <= 4, $"round-trip interior maxDelta={maxDelta}");
        Cleanup(backDelta, tempDelta, srcDelta);
    }

    [Fact]
    public void UniformColor16Bit_Rotated_StaysUniformInInterior()
    {
        var store = NewStore();
        (int R, int G, int B, int A) color = (40000, 20000, 10000, 65535);
        var src = Build16(new SizeI(128, 128), (_, _) => color, store, out var srcDelta);

        var rot = TileResampler.Resample(
            src,
            TransformModel.Affine(Matrix3x2D.Rotation(Math.PI / 9, new PointD(64, 64))),
            ResampleFilter.Bilinear,
            new RectI(0, 0, 128, 128),
            store,
            out var rotDelta,
            ct: TestContext.Current.CancellationToken
        );

        for (int y = 32; y < 96; y++)
        for (int x = 32; x < 96; x++)
        {
            var (r, g, b, a) = ReadRgba16(rot, x, y);
            Assert.True(Math.Abs(r - color.R) <= 1, $"R {r} at ({x},{y})");
            Assert.True(Math.Abs(g - color.G) <= 1, $"G {g} at ({x},{y})");
            Assert.True(Math.Abs(b - color.B) <= 1, $"B {b} at ({x},{y})");
            Assert.True(Math.Abs(a - color.A) <= 1, $"A {a} at ({x},{y})");
        }
        Cleanup(rotDelta, srcDelta);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    [Fact]
    public void Kernels_come_from_the_shared_table()
    {
        var filters = Enum.GetValues<ResampleFilter>();
        Assert.Equal(6, filters.Length);
        foreach (var filter in filters)
        {
            Assert.Equal(ResampleKernel.Radius(filter), ResampleKernels.Radius(filter));
            foreach (double t in new[] { 0, 0.25, 0.5, 1, 1.5, 2.5 })
            {
                Assert.Equal(ResampleKernel.Evaluate(filter, t), ResampleKernels.Evaluate(filter, t));
                Assert.Equal(ResampleKernel.Evaluate(filter, -t), ResampleKernels.Evaluate(filter, -t));
            }
        }
    }

    // The expected side is the tile resampler's own rule written out again over the shared kernel table: taps from
    // ceil(c - r*s) to floor(c + r*s), normalised over that whole range, a tap outside the layer adding neither
    // colour nor coverage; a horizontal pass kept as floats, then the vertical pass and the rounding.
    [Theory]
    [InlineData(ResampleFilter.Box)]
    [InlineData(ResampleFilter.Mitchell)]
    public void Box_and_mitchell_resize_a_layer(ResampleFilter filter)
    {
        const int Source = 16;
        const int Target = 8;
        static (int R, int G, int B, int A) Pixel(int x, int y) =>
            ((x * 16) + 3, (y * 15) + 7, ((x * 7) ^ (y * 13)) & 255, y < 4 ? 255 : (40 + (x * 13) + (y * 3)) & 255);

        var store = NewStore();
        var source = Build8(new SizeI(Source, Source), Pixel, store, out var sourceDelta);
        var resized = TileResampler.Resample(
            source,
            TransformModel.Affine(Matrix3x2D.Scale(0.5, 0.5)),
            filter,
            new RectI(0, 0, Target, Target),
            store,
            out var resizedDelta,
            ct: TestContext.Current.CancellationToken
        );

        const double Scale = 2.0;
        double radius = ResampleKernel.Radius(filter) * Scale;
        var taps = new (int Start, double[] Weights)[Target];
        for (int d = 0; d < Target; d++)
        {
            double centre = (Scale * (d + 0.5)) - 0.5;
            int start = (int)Math.Ceiling(centre - radius);
            var weights = new double[(int)Math.Floor(centre + radius) - start + 1];
            double sum = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                weights[i] = ResampleKernel.Evaluate(filter, (centre - (start + i)) / Scale);
                sum += weights[i];
            }
            for (int i = 0; i < weights.Length; i++)
                weights[i] /= sum;
            taps[d] = (start, weights);
        }

        var rows = new float[Source, Target, 4];
        for (int sy = 0; sy < Source; sy++)
        for (int dx = 0; dx < Target; dx++)
        {
            double r = 0,
                g = 0,
                b = 0,
                a = 0;
            var (start, weights) = taps[dx];
            for (int k = 0; k < weights.Length; k++)
            {
                int sx = start + k;
                if (sx < 0 || sx >= Source)
                    continue;
                var pixel = Pixel(sx, sy);
                double w = weights[k];
                double alpha = pixel.A * (1.0 / 255);
                r += w * pixel.R * alpha;
                g += w * pixel.G * alpha;
                b += w * pixel.B * alpha;
                a += w * pixel.A;
            }
            rows[sy, dx, 0] = (float)r;
            rows[sy, dx, 1] = (float)g;
            rows[sy, dx, 2] = (float)b;
            rows[sy, dx, 3] = (float)a;
        }

        static int Channel(double value) => Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), 0, 255);
        bool partial = false;
        for (int dy = 0; dy < Target; dy++)
        for (int dx = 0; dx < Target; dx++)
        {
            double r = 0,
                g = 0,
                b = 0,
                a = 0;
            var (start, weights) = taps[dy];
            for (int k = 0; k < weights.Length; k++)
            {
                int sy = start + k;
                if (sy < 0 || sy >= Source)
                    continue;
                double w = weights[k];
                r += w * rows[sy, dx, 0];
                g += w * rows[sy, dx, 1];
                b += w * rows[sy, dx, 2];
                a += w * rows[sy, dx, 3];
            }
            int alpha = (int)Math.Round(a, MidpointRounding.AwayFromZero);
            var expected =
                alpha <= 0
                    ? (0, 0, 0, 0)
                    : (Channel(r * (255 / a)), Channel(g * (255 / a)), Channel(b * (255 / a)), Math.Min(alpha, 255));
            Assert.Equal(expected, ReadRgba(resized, dx, dy));
            partial |= expected.Item4 is > 0 and < 255;
        }
        Assert.True(partial, "the layer should hold translucent pixels, so the premultiplied path is exercised");

        Cleanup(resizedDelta, sourceDelta);
    }

    [Theory]
    [InlineData(64, 2048, 2048, 64)]
    [InlineData(2048, 2048, 2048, 100)]
    public void A_scale_keeps_no_buffer_of_target_width_times_source_height(int width, int height, int toWidth, int toHeight)
    {
        var store = NewStore();
        var src = TileSurface.CreateUniform(new SizeI(width, height), TileFormat.Bgra8, 0xFF336699ul, store);
        var scale = Matrix3x2D.Scale((double)toWidth / width, (double)toHeight / height);

        long before = GC.GetAllocatedBytesForCurrentThread();
        var scaled = TileResampler.Resample(
            src,
            TransformModel.Affine(scale),
            ResampleFilter.Bilinear,
            new RectI(0, 0, toWidth, toHeight),
            store,
            out var delta,
            ct: TestContext.Current.CancellationToken
        );
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 16L * toWidth * height / 4, $"{allocated} bytes were allocated");
        Assert.Equal((0x33, 0x66, 0x99, 0xFF), ReadRgba(scaled, toWidth / 2, toHeight / 2));
        Cleanup(delta);
    }

    // The separable scale works tile by tile; its pixels may not depend on where a tile begins, nor on the axis' sign.
    [Theory]
    [InlineData(1.7, 0.6)]
    [InlineData(-0.6, -1.7)]
    public void A_scale_over_several_tiles_matches_direct_sampling(double sx, double sy)
    {
        var store = NewStore();
        var src = Build8(
            new SizeI(300, 520),
            (x, y) => ((x * 7) & 255, (y * 5) & 255, (x + y) & 255, (x * y) % 97 < 60 ? 255 : 90),
            store,
            out var srcDelta
        );
        var model = TransformModel.Affine(Matrix3x2D.Scale(sx, sy));
        int width = (int)(300 * Math.Abs(sx)),
            height = (int)(520 * Math.Abs(sy));
        var dest = new RectI(sx < 0 ? -width : 0, sy < 0 ? -height : 0, width, height);
        var ct = TestContext.Current.CancellationToken;

        var separable = TileResampler.Resample(
            src,
            model,
            ResampleFilter.Bicubic,
            dest,
            store,
            ResampleStrategy.SeparableTwoPass,
            out var a,
            ct: ct
        );
        var direct = TileResampler.Resample(
            src,
            model,
            ResampleFilter.Bicubic,
            dest,
            store,
            ResampleStrategy.DirectSampling,
            out var b,
            ct: ct
        );

        foreach (int y in Enumerable.Range(0, height).Where(y => y % 7 == 0 || y % 256 is 0 or 255))
            for (int x = 0; x < width; x++)
            {
                var s = ReadRgba(separable, x, y);
                var d = ReadRgba(direct, x, y);
                bool close =
                    Math.Abs(s.R - d.R) <= 1 && Math.Abs(s.G - d.G) <= 1 && Math.Abs(s.B - d.B) <= 1 && Math.Abs(s.A - d.A) <= 1;
                Assert.True(close, $"({x}, {y}) is {s}, sampled directly {d}");
            }
        Cleanup(a, b, srcDelta);
    }

    private static void Cleanup(params TileDeltaSet[] deltas)
    {
        foreach (var d in deltas)
        {
            d.ReleaseAfters();
            d.Dispose();
        }
    }

    private static TileSurface Build8(
        SizeI size,
        Func<int, int, (int R, int G, int B, int A)> fn,
        TileStore store,
        out TileDeltaSet delta
    )
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            for (int py = 0; py < TileFormat.TileSize; py++)
            for (int px = 0; px < TileFormat.TileSize; px++)
            {
                int x = tx * TileFormat.TileSize + px,
                    y = ty * TileFormat.TileSize + py;
                if (x >= size.Width || y >= size.Height)
                    continue;
                var (r, g, b, a) = fn(x, y);
                int i = (py * TileFormat.TileSize + px) * 4;
                span[i] = (byte)b;
                span[i + 1] = (byte)g;
                span[i + 2] = (byte)r;
                span[i + 3] = (byte)a;
            }
        }
        return writer.Complete(out delta);
    }

    private static TileSurface Build16(
        SizeI size,
        Func<int, int, (int R, int G, int B, int A)> fn,
        TileStore store,
        out TileDeltaSet delta
    )
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra16, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = MemoryMarshal.Cast<byte, ushort>(writer.GetTileSpan(new TileIndex(tx, ty)));
            for (int py = 0; py < TileFormat.TileSize; py++)
            for (int px = 0; px < TileFormat.TileSize; px++)
            {
                int x = tx * TileFormat.TileSize + px,
                    y = ty * TileFormat.TileSize + py;
                if (x >= size.Width || y >= size.Height)
                    continue;
                var (r, g, b, a) = fn(x, y);
                int i = (py * TileFormat.TileSize + px) * 4;
                span[i] = (ushort)b;
                span[i + 1] = (ushort)g;
                span[i + 2] = (ushort)r;
                span[i + 3] = (ushort)a;
            }
        }
        return writer.Complete(out delta);
    }

    private static (int R, int G, int B, int A) ReadRgba(TileSurface s, int x, int y)
    {
        using var lease = s.ReadTile(new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize));
        int lx = x % TileFormat.TileSize,
            ly = y % TileFormat.TileSize;
        int i = (ly * TileFormat.TileSize + lx) * 4;
        var px = lease.Pixels;
        return (px[i + 2], px[i + 1], px[i], px[i + 3]);
    }

    private static (int R, int G, int B, int A) ReadRgba16(TileSurface s, int x, int y)
    {
        using var lease = s.ReadTile(new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize));
        var px = MemoryMarshal.Cast<byte, ushort>(lease.Pixels.ToArray());
        int lx = x % TileFormat.TileSize,
            ly = y % TileFormat.TileSize;
        int i = (ly * TileFormat.TileSize + lx) * 4;
        return (px[i + 2], px[i + 1], px[i], px[i + 3]);
    }

    private static PixelBuffer ToPixelBuffer(TileSurface s, BitDepth depth)
    {
        var buf = PixelBuffer.Allocate(s.Size.Width, s.Size.Height, 4, depth);
        for (int y = 0; y < s.Size.Height; y++)
        for (int x = 0; x < s.Size.Width; x++)
        {
            var (r, g, b, a) = depth == BitDepth.Sixteen ? ReadRgba16(s, x, y) : ReadRgba(s, x, y);
            buf.SetSample(x, y, 0, r);
            buf.SetSample(x, y, 1, g);
            buf.SetSample(x, y, 2, b);
            buf.SetSample(x, y, 3, a);
        }
        return buf;
    }
}
