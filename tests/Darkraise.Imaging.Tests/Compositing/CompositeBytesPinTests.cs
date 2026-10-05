using System.Collections.Immutable;
using System.Security.Cryptography;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

// Pins the exact bytes the normal composite path produces for a tree that reaches every compositor
// branch that masks, rasterizes parametric content or renders effects, at level 0 and at the derived
// levels. A comparison of two paths cannot catch a change that moves both, so the expected hashes were
// taken from the compositor as it stood before the walk context existed. Shapes stand in for text
// because text rasterizes through DirectWrite, whose output is not guaranteed identical across machines.
public sealed class CompositeBytesPinTests
{
    private const int T = TileFormat.TileSize;
    private const int Canvas = 2 * T;

    [Theory]
    [InlineData(0, "16A1CAA8F32D6A9F888CEBCE2BD22B95E99EA43BAB2CF535186285A32CA05E31")]
    [InlineData(1, "1C4E825614FBBDB09EF10A1928B4F968A14E0A56CFBE848D1FBEC215E98819F0")]
    [InlineData(2, "0E9E785902A2715613C9E585836BD260161614C35F961ED8C789F376548DEF8C")]
    public void ANormalCompositeKeepsItsPinnedBytes(int level, string expected)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var revision = Revision(store);
        using var compositor = new Compositor(new LayerTreeCompositeProvider(), store);
        int tiles = Math.Max(1, Canvas / T >> level);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int ty = 0; ty < tiles; ty++)
        for (int tx = 0; tx < tiles; tx++)
        {
            using var lease = compositor.CompositeTile(
                revision,
                compositor.TakeStamp(),
                level,
                new TileIndex(tx, ty),
                TestContext.Current.CancellationToken
            );
            sha.AppendData(lease.Pixels);
        }
        Assert.Equal(expected, Convert.ToHexString(sha.GetHashAndReset()));
    }

    private static DocumentRevision Revision(TileStore store)
    {
        var size = new SizeI(Canvas, Canvas);

        var isolated = new GroupLayer(
            Common(10, mode: BlendMode.Multiply, opacity: 0.9f, mask: Mask(store, 1, 255)),
            ImmutableArray.Create<LayerNode>(
                Raster(store, 11, 3, new PointI(-30, 20)),
                Shape(12, new EllipseGeometry(new RectD(200, 150, 220, 180)), Blue)
            )
        );

        var maskedShape = Shape(
            22,
            new RectangleGeometry(new RectD(60, 300, 330, 140), 18),
            Yellow,
            mask: Mask(store, 3, 0)
        );
        var passThrough = new GroupLayer(
            Common(20, mode: BlendMode.PassThrough, opacity: 0.6f, mask: Mask(store, 2, 0)),
            ImmutableArray.Create<LayerNode>(Raster(store, 21, 5, new PointI(70, -10)), maskedShape)
        );

        var invert = new AdjustmentLayer(
            Common(30, mask: Mask(store, 4, 0)),
            AdjustmentKind.Invert,
            new InvertParameters()
        );

        var effects = new LayerEffectStack([
            new DropShadowEffect(Black, 0.8f, 9, 135, 6, 0.1f, BlendMode.Multiply, true),
            new StrokeEffect(
                new SolidPaint(Blue),
                3,
                StrokeAlignment.Outside,
                BlendMode.Normal,
                1f,
                true
            ),
        ]);
        var rasterWithEffects = Raster(
            store,
            40,
            7,
            new PointI(150, 110),
            size: new SizeI(230, 190),
            mask: Mask(store, 5, 255),
            effects: effects
        );
        var shapeWithEffects = new ShapeLayer(
            Common(
                50,
                mask: Mask(store, 6, 0),
                effects: new LayerEffectStack([
                    new DropShadowEffect(Black, 0.7f, 14, 60, 10, 0f, BlendMode.Normal, true),
                    new StrokeEffect(
                        new SolidPaint(Red),
                        4,
                        StrokeAlignment.Center,
                        BlendMode.Normal,
                        0.8f,
                        true
                    ),
                ])
            ),
            new ShapeContent(
                new EllipseGeometry(new RectD(240, 230, 200, 170)),
                new SolidPaint(Green),
                null,
                Matrix3x2D.Identity
            )
        );

        var clipBase = Raster(
            store,
            60,
            11,
            new PointI(20, 250),
            size: new SizeI(300, 230),
            mask: Mask(store, 7, 255)
        );
        var clipped = Raster(store, 61, 13, new PointI(0, 200), clip: true);
        var clippedShape = new ShapeLayer(
            Common(62, clip: true, opacity: 0.75f),
            new ShapeContent(
                new RectangleGeometry(new RectD(40, 280, 200, 150), 0),
                new SolidPaint(Red),
                null,
                Matrix3x2D.Identity
            )
        );

        var root = GroupLayer
            .NewRoot(size)
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    Raster(store, 1, 1, new PointI(0, 0), size: size, opaque: true),
                    isolated,
                    passThrough,
                    invert,
                    rasterWithEffects,
                    shapeWithEffects,
                    clipBase,
                    clipped,
                    clippedShape
                )
            );
        return DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
    }

    private static readonly ColorRgba Red = new(220, 30, 30, 255);
    private static readonly ColorRgba Green = new(30, 190, 70, 255);
    private static readonly ColorRgba Blue = new(20, 40, 230, 255);
    private static readonly ColorRgba Yellow = new(255, 240, 0, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static LayerCommon Common(
        uint id,
        BlendMode mode = BlendMode.Normal,
        float opacity = 1f,
        bool clip = false,
        LayerMask? mask = null,
        LayerEffectStack? effects = null
    ) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            opacity,
            1f,
            mode,
            LayerLocks.None,
            clip,
            mask,
            effects ?? LayerEffectStack.Empty,
            id
        );

    private static ShapeLayer Shape(
        uint id,
        ShapeGeometry geometry,
        ColorRgba fill,
        LayerMask? mask = null
    ) =>
        new(
            Common(id, mask: mask),
            new ShapeContent(geometry, new SolidPaint(fill), null, Matrix3x2D.Identity)
        );

    // Premultiplied BGRA with alpha and colour varying per pixel, so every tile differs and a derived
    // level genuinely blends four distinct children.
    private static RasterLayer Raster(
        TileStore store,
        uint id,
        int seed,
        PointI offset,
        SizeI? size = null,
        bool opaque = false,
        bool clip = false,
        LayerMask? mask = null,
        LayerEffectStack? effects = null
    )
    {
        var s = size ?? new SizeI(260, 240);
        var surface = TileSurface.CreateUniform(s, TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(s);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
            {
                int gx = tx * T + x,
                    gy = ty * T + y;
                int a = opaque ? 255 : 40 + ((gx * 3 + gy * 5 + seed * 17) % 216);
                int o = (y * T + x) * 4;
                span[o] = (byte)((gx * 7 + seed * 31) % 256 * a / 255);
                span[o + 1] = (byte)((gy * 5 + seed * 13) % 256 * a / 255);
                span[o + 2] = (byte)(((gx ^ gy) + seed * 7) % 256 * a / 255);
                span[o + 3] = (byte)a;
            }
        }
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return new RasterLayer(
            Common(id, clip: clip, mask: mask, effects: effects),
            result,
            offset
        );
    }

    // A mask smaller than the canvas and offset from it, so both painted coverage and the default value
    // outside the mask surface reach the composite.
    private static LayerMask Mask(TileStore store, int seed, byte defaultValue)
    {
        var s = new SizeI(300, 280);
        var surface = TileSurface.CreateUniform(s, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(s);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
            {
                int gx = tx * T + x,
                    gy = ty * T + y;
                span[y * T + x] = (byte)((gx * (seed + 2) + gy * (seed + 5)) % 256);
            }
        }
        var result = writer.Complete(out var delta);
        delta.Dispose();
        return new LayerMask(
            MaskSurface.FromSurface(result),
            defaultValue: defaultValue,
            offset: new PointI(seed * 23, seed * 17),
            enabled: true,
            linkedToLayer: true
        );
    }
}
