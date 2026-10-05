using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

// The compositor's wide paths must be BIT-IDENTICAL to the per-pixel arithmetic they replaced, not
// merely close: every golden in this repository resolves a governed tolerance row and a one-ulp drift
// would be a silent change to what the product renders. The oracle below is an independent scalar
// re-statement of that arithmetic — it reads each pixel itself, samples the mask itself, and calls
// BlendMath.OverPixel per pixel — so agreement is evidence rather than a tautology.
public sealed class CompositeKernelParityTests
{
    private const int T = TileFormat.TileSize;

    public static IEnumerable<object[]> Depths() =>
        [
            [ColorDepth.Bpc8, TileFormat.Bgra8],
            [ColorDepth.Bpc16, TileFormat.Bgra16],
        ];

    [Theory]
    [MemberData(nameof(Depths))]
    public void NonUniformStack_MatchesScalarCompositeByteForByte(
        ColorDepth depth,
        TileFormat format
    )
    {
        var store = TileStore.CreateForTests(1L << 30);
        var rnd = new Random(20260818);
        var layers = new List<LayerNode>
        {
            Raster(1, Noise(store, format, new SizeI(700, 520), rnd), new PointI(0, 0)),
            // A layer whose offset straddles source-tile boundaries on both axes.
            Raster(2, Noise(store, format, new SizeI(400, 400), rnd), new PointI(-37, 91), 0.63f),
            // A layer that stops mid-tile, so part of every tile it touches is off its footprint.
            Raster(3, Noise(store, format, new SizeI(190, 130), rnd), new PointI(300, 40), 0.5f),
            // A mixed surface: some tiles inline-uniform, some transparent-uniform, some written.
            Raster(4, Mixed(store, format, new SizeI(600, 512), rnd), new PointI(11, -13), 0.9f),
        };
        AssertMatchesOracle(store, layers, depth, format, new SizeI(700, 520));
    }

    [Theory]
    [MemberData(nameof(Depths))]
    public void MaskedAndModed_MatchesScalarCompositeByteForByte(
        ColorDepth depth,
        TileFormat format
    )
    {
        var store = TileStore.CreateForTests(1L << 30);
        var rnd = new Random(4242);
        var modes = Enum.GetValues<BlendMode>();
        var layers = new List<LayerNode>
        {
            Raster(1, Noise(store, format, new SizeI(520, 400), rnd), new PointI(0, 0)),
        };
        uint id = 2;
        foreach (var mode in modes)
        {
            var mask = id % 3 == 0 ? null : NoiseMask(store, new SizeI(400, 300), rnd, id);
            layers.Add(
                Raster(
                    id,
                    Noise(store, format, new SizeI(390, 310), rnd),
                    new PointI(((int)id * 13) - 40, ((int)id * 7) - 20),
                    0.35f + (id % 5 * 0.15f),
                    mode,
                    mask
                )
            );
            id++;
        }
        AssertMatchesOracle(store, layers, depth, format, new SizeI(520, 400));
    }

    [Fact]
    public void QuantizeKernel_MatchesDepthFromUnit_IncludingOutOfRangeAccumulators()
    {
        var rnd = new Random(7);
        var acc = new float[T * T * 4];
        float[] awkward = [0f, -0f, 1f, -1e-9f, 1.0000001f, 1e-30f, 0.5f, 255f, -3f];
        for (int i = 0; i < acc.Length; i++)
            acc[i] =
                i % 37 == 0 ? awkward[rnd.Next(awkward.Length)] : (float)rnd.NextDouble() * 1.02f;

        foreach (bool is16 in new[] { false, true })
        {
            int bpp = is16 ? 8 : 4;
            var wide = new byte[T * T * bpp];
            bool any = CompositeKernels.Quantize(acc, wide, T * T, is16);
            var expected = new byte[T * T * bpp];
            bool expectedAny = false;
            for (int i = 0; i < T * T; i++)
            {
                if (acc[(i * 4) + 3] > 0f)
                    expectedAny = true;
                WriteReference(expected, i, acc, is16);
            }
            Assert.Equal(expectedAny, any);
            Assert.Equal(expected, wide);
        }
    }

    [Fact]
    public void Downsample_MatchesBoxAveragePerChannel()
    {
        var rnd = new Random(66);
        var src = new byte[TileFormat.Bgra8.BytesPerTile];
        rnd.NextBytes(src);
        for (int qy = 0; qy < 2; qy++)
        for (int qx = 0; qx < 2; qx++)
        {
            var dst = new byte[TileFormat.Bgra8.BytesPerTile];
            PyramidMath.Downsample2x2(src, dst, qx, qy, TileFormat.Bgra8);
            for (int dy = 0; dy < T / 2; dy++)
            for (int dx = 0; dx < T / 2; dx++)
            for (int c = 0; c < 4; c++)
            {
                int so = ((2 * dy * T) + (2 * dx)) * 4;
                int doff = ((((qy * (T / 2)) + dy) * T) + (qx * (T / 2)) + dx) * 4;
                int expected =
                    (
                        src[so + c]
                        + src[so + 4 + c]
                        + src[so + (T * 4) + c]
                        + src[so + ((T + 1) * 4) + c]
                        + 2
                    ) / 4;
                if (expected != dst[doff + c])
                    Assert.Fail(
                        $"q{qx},{qy} d{dx},{dy} ch{c}: expected {expected}, got {dst[doff + c]}"
                    );
            }
        }
    }

    // Every run length from 1 to 256 so the wide body's tail (count % 8) is exercised at every offset,
    // against a reference that unpacks and blends one pixel at a time.
    [Fact]
    public void FusedByteSourceBlend_MatchesUnpackThenBlendPerPixel()
    {
        var rnd = new Random(19);
        var bytes = new byte[T * 4];
        rnd.NextBytes(bytes);
        var shorts = new ushort[T * 4];
        for (int i = 0; i < shorts.Length; i++)
            shorts[i] = (ushort)rnd.Next(65536);

        for (int count = 1; count <= T; count++)
        {
            var seed = new float[count * 4];
            var cover = new float[count * 4];
            for (int i = 0; i < count; i++)
            {
                float c = (i + count) % 5 == 0 ? 1f : (float)rnd.NextDouble();
                for (int ch = 0; ch < 4; ch++)
                {
                    // Half the runs start transparent, the state a root tile is cleared to.
                    seed[(i * 4) + ch] = count % 2 == 0 ? 0f : (float)rnd.NextDouble();
                    cover[(i * 4) + ch] = c;
                }
            }

            var actual8 = (float[])seed.Clone();
            CompositeKernels.OverNormal8(actual8, bytes, cover, count);
            var expected8 = (float[])seed.Clone();
            for (int i = 0; i < count; i++)
                Reference(
                    expected8,
                    i * 4,
                    bytes[(i * 4) + 2] / 255f,
                    bytes[(i * 4) + 1] / 255f,
                    bytes[i * 4] / 255f,
                    bytes[(i * 4) + 3] / 255f,
                    cover[i * 4]
                );
            AssertBitEqual(expected8, actual8);

            var actual16 = (float[])seed.Clone();
            CompositeKernels.OverNormal16(actual16, shorts, cover, count);
            var expected16 = (float[])seed.Clone();
            for (int i = 0; i < count; i++)
                Reference(
                    expected16,
                    i * 4,
                    shorts[(i * 4) + 2] / 65535f,
                    shorts[(i * 4) + 1] / 65535f,
                    shorts[i * 4] / 65535f,
                    shorts[(i * 4) + 3] / 65535f,
                    cover[i * 4]
                );
            AssertBitEqual(expected16, actual16);
        }
    }

    private static void Reference(
        float[] acc,
        int o,
        float sr,
        float sg,
        float sb,
        float sa,
        float cover
    ) =>
        BlendMath.OverPixel(
            BlendMode.Normal,
            acc[o],
            acc[o + 1],
            acc[o + 2],
            acc[o + 3],
            sr,
            sg,
            sb,
            sa,
            cover,
            out acc[o],
            out acc[o + 1],
            out acc[o + 2],
            out acc[o + 3]
        );

    [Fact]
    public void OverNormalKernels_MatchBlendMathPerPixel()
    {
        var rnd = new Random(101);
        // Alpha reaches exactly 0 and exactly 1 often, because those are the branch edges: a zero
        // output alpha takes OverPixel's early return and a full one takes the division by 1.
        float Sample() =>
            rnd.Next(6) switch
            {
                0 => 0f,
                1 => 1f,
                _ => (float)rnd.NextDouble(),
            };

        for (int trial = 0; trial < 60; trial++)
        {
            int count = 1 + rnd.Next(T);
            var acc = new float[count * 4];
            var src = new float[count * 4];
            var cover = new float[count * 4];
            // Trials 0-19 hold the accumulator entirely transparent, which is the state every root
            // tile starts in and the one the wide Over collapses the backdrop terms away for. Random
            // data would never produce a fully zero vector, so the collapsed path needs its own runs.
            bool clearBackdrop = trial < 20;
            for (int i = 0; i < count; i++)
            {
                float c = Sample();
                for (int ch = 0; ch < 4; ch++)
                {
                    acc[(i * 4) + ch] =
                        clearBackdrop ? 0f
                        : ch == 3 ? Sample()
                        : (float)rnd.NextDouble();
                    src[(i * 4) + ch] = ch == 3 ? Sample() : (float)rnd.NextDouble();
                    cover[(i * 4) + ch] = c;
                }
            }
            // The uniform-source kernel must agree with the same reference for a constant source.
            var flat = (float[])acc.Clone();
            var flatExpected = (float[])acc.Clone();
            for (int i = 0; i < count * 4; i += 4)
                BlendMath.OverPixel(
                    BlendMode.Normal,
                    flatExpected[i],
                    flatExpected[i + 1],
                    flatExpected[i + 2],
                    flatExpected[i + 3],
                    src[0],
                    src[1],
                    src[2],
                    src[3],
                    cover[i],
                    out flatExpected[i],
                    out flatExpected[i + 1],
                    out flatExpected[i + 2],
                    out flatExpected[i + 3]
                );
            CompositeKernels.OverNormalUniform(flat, src[0], src[1], src[2], src[3], cover, count);
            AssertBitEqual(flatExpected, flat);
        }
    }

    private static void AssertBitEqual(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(
                BitConverter.SingleToInt32Bits(expected[i]),
                BitConverter.SingleToInt32Bits(actual[i])
            );
    }

    private static void AssertMatchesOracle(
        TileStore store,
        List<LayerNode> layers,
        ColorDepth depth,
        TileFormat format,
        SizeI canvas
    )
    {
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            canvas,
            72,
            depth,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren(layers.ToImmutableArray())
        );
        var comp = new LayerCompositor(format);
        var (tilesX, tilesY) = TileMath.TileCount(canvas);
        int compared = 0;
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var tile = new TileIndex(tx, ty);
            var actual = new byte[format.BytesPerTile];
            bool any = comp.CompositeRootTile(rev, tile, actual);
            var expected = ScalarComposite(rev, tile, format, out bool expectedAny);
            Assert.Equal(expectedAny, any);
            for (int i = 0; i < expected.Length; i++)
                if (expected[i] != actual[i])
                    Assert.Fail(
                        $"tile {tx},{ty} byte {i}: expected {expected[i]}, got {actual[i]} ({depth})"
                    );
            compared++;
        }
        Assert.True(compared >= 4, $"only {compared} tiles compared");
    }

    // The pre-change algorithm, restated: one ReadLayerPixel per pixel, one mask sample per pixel, one
    // BlendMath.OverPixel per pixel, then Depth*.FromUnit per channel.
    private static byte[] ScalarComposite(
        DocumentRevision rev,
        TileIndex tile,
        TileFormat format,
        out bool any
    )
    {
        bool is16 = format.Depth == PixelDepth.Unorm16;
        var acc = new float[T * T * 4];
        int baseX = tile.X * T,
            baseY = tile.Y * T;
        foreach (var node in rev.Root.Children)
        {
            var r = (RasterLayer)node;
            if (!r.IsVisible)
                continue;
            for (int py = 0; py < T; py++)
            for (int px = 0; px < T; px++)
            {
                int cx = baseX + px,
                    cy = baseY + py;
                if (!ReadLayerPixel(r, cx, cy, is16, out var s))
                    continue;
                byte cov8 = MaskSampling.Coverage8(r.Mask, cx, cy);
                float cover = cov8 * (1f / 255f) * r.Opacity;
                int o = ((py * T) + px) * 4;
                BlendMath.OverPixel(
                    r.BlendMode,
                    acc[o],
                    acc[o + 1],
                    acc[o + 2],
                    acc[o + 3],
                    s.R,
                    s.G,
                    s.B,
                    s.A,
                    cover,
                    out acc[o],
                    out acc[o + 1],
                    out acc[o + 2],
                    out acc[o + 3]
                );
            }
        }
        var dst = new byte[format.BytesPerTile];
        any = false;
        for (int i = 0; i < T * T; i++)
        {
            if (acc[(i * 4) + 3] > 0f)
                any = true;
            WriteReference(dst, i, acc, is16);
        }
        return dst;
    }

    private static void WriteReference(byte[] dst, int i, float[] acc, bool is16)
    {
        int o = i * 4;
        if (!is16)
        {
            dst[o] = Depth8.FromUnit(acc[o + 2]);
            dst[o + 1] = Depth8.FromUnit(acc[o + 1]);
            dst[o + 2] = Depth8.FromUnit(acc[o]);
            dst[o + 3] = Depth8.FromUnit(acc[o + 3]);
        }
        else
        {
            var d = MemoryMarshal.Cast<byte, ushort>(dst.AsSpan());
            d[o] = Depth16.FromUnit(acc[o + 2]);
            d[o + 1] = Depth16.FromUnit(acc[o + 1]);
            d[o + 2] = Depth16.FromUnit(acc[o]);
            d[o + 3] = Depth16.FromUnit(acc[o + 3]);
        }
    }

    private readonly record struct Rgba(float R, float G, float B, float A);

    private static bool ReadLayerPixel(RasterLayer r, int cx, int cy, bool is16, out Rgba s)
    {
        s = default;
        int lx = cx - r.Offset.X,
            ly = cy - r.Offset.Y;
        var surface = r.Surface;
        if (lx < 0 || ly < 0 || lx >= surface.Size.Width || ly >= surface.Size.Height)
            return false;
        var idx = new TileIndex(lx / T, ly / T);
        int inner = ((ly % T) * T) + (lx % T);
        if (surface.TryGetUniform(idx, out ulong u))
        {
            s = is16
                ? new Rgba(
                    ((u >> 32) & 0xFFFF) / 65535f,
                    ((u >> 16) & 0xFFFF) / 65535f,
                    (u & 0xFFFF) / 65535f,
                    ((u >> 48) & 0xFFFF) / 65535f
                )
                : new Rgba(
                    ((u >> 16) & 0xFF) / 255f,
                    ((u >> 8) & 0xFF) / 255f,
                    (u & 0xFF) / 255f,
                    ((u >> 24) & 0xFF) / 255f
                );
            return s.A > 0f || u != 0;
        }
        using var lease = surface.ReadTile(idx);
        if (!is16)
        {
            var p = lease.Pixels.Slice(inner * 4, 4);
            s = new Rgba(p[2] / 255f, p[1] / 255f, p[0] / 255f, p[3] / 255f);
        }
        else
        {
            var p = MemoryMarshal.Cast<byte, ushort>(lease.Pixels).Slice(inner * 4, 4);
            s = new Rgba(p[2] / 65535f, p[1] / 65535f, p[0] / 65535f, p[3] / 65535f);
        }
        return true;
    }

    private static RasterLayer Raster(
        uint id,
        TileSurface surface,
        PointI offset,
        float opacity = 1f,
        BlendMode mode = BlendMode.Normal,
        LayerMask? mask = null
    ) =>
        new(
            new LayerCommon(
                new LayerId(id),
                $"L{id}",
                true,
                opacity,
                1f,
                mode,
                LayerLocks.None,
                false,
                mask,
                LayerEffectStack.Empty,
                id
            ),
            surface,
            offset
        );

    private static TileSurface Noise(TileStore store, TileFormat format, SizeI size, Random rnd)
    {
        var surface = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
            FillNoise(writer.GetTileSpan(new TileIndex(tx, ty)), rnd);
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return result;
    }

    // Every representation the read has to distinguish, side by side in one surface: transparent
    // uniform (the run the composite skips outright), opaque uniform, and a written tile.
    private static TileSurface Mixed(TileStore store, TileFormat format, SizeI size, Random rnd)
    {
        var surface = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            int kind = (tx + (ty * tilesX)) % 3;
            var idx = new TileIndex(tx, ty);
            if (kind == 0)
                continue; // left transparent-uniform
            if (kind == 1)
                writer.SetUniform(
                    idx,
                    format.Depth == PixelDepth.Unorm16
                        ? 0x8000_4000_2000_C000ul
                        : (ulong)(0xC0402080u)
                );
            else
                FillNoise(writer.GetTileSpan(idx), rnd);
        }
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return result;
    }

    private static void FillNoise(Span<byte> span, Random rnd)
    {
        rnd.NextBytes(span);
        // Force some fully transparent and some fully opaque pixels into every tile.
        for (int i = 0; i < span.Length; i += 4)
        {
            if (i % 40 == 0)
                span[i + 3] = 0;
            else if (i % 17 == 0)
                span[i + 3] = 255;
        }
    }

    private static LayerMask NoiseMask(TileStore store, SizeI size, Random rnd, uint id)
    {
        var surface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
            rnd.NextBytes(writer.GetTileSpan(new TileIndex(tx, ty)));
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return new LayerMask(
            MaskSurface.FromSurface(result),
            defaultValue: (byte)(id % 2 == 0 ? 0 : 255),
            offset: new PointI((int)id * 5, (int)id * -3),
            enabled: id % 7 != 0,
            linkedToLayer: true
        );
    }
}
