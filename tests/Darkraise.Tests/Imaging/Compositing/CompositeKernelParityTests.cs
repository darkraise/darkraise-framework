using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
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
    public void NonUniformStack_MatchesScalarCompositeByteForByte(ColorDepth depth, TileFormat format)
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
    public void MaskedAndModed_MatchesScalarCompositeByteForByte(ColorDepth depth, TileFormat format)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var rnd = new Random(4242);
        var modes = Enum.GetValues<BlendMode>();
        var layers = new List<LayerNode> { Raster(1, Noise(store, format, new SizeI(520, 400), rnd), new PointI(0, 0)) };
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
        var comp = new LayerCompositor(format, global::Darkraise.Imaging.Testing.TestEngines.Text);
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
                    Assert.Fail($"tile {tx},{ty} byte {i}: expected {expected[i]}, got {actual[i]} ({depth})");
            compared++;
        }
        Assert.True(compared >= 4, $"only {compared} tiles compared");
    }

    // The pre-change algorithm, restated: one ReadLayerPixel per pixel, one mask sample per pixel, one
    // BlendMath.OverPixel per pixel, then Depth*.FromUnit per channel.
    private static byte[] ScalarComposite(DocumentRevision rev, TileIndex tile, TileFormat format, out bool any)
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
                : new Rgba(((u >> 16) & 0xFF) / 255f, ((u >> 8) & 0xFF) / 255f, (u & 0xFF) / 255f, ((u >> 24) & 0xFF) / 255f);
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
                writer.SetUniform(idx, format.Depth == PixelDepth.Unorm16 ? 0x8000_4000_2000_C000ul : (ulong)(0xC0402080u));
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
