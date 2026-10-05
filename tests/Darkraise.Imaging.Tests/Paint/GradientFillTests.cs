using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
// Aliased deliberately. There are TWO types called GradientSpec and two called GradientPlacement — the
// Ops.Paint pair the renderer consumes, and the Documents pair belonging to fill layers, which carries
// no alpha track and no dither flag. With both namespaces imported the compiler calls it ambiguous; with
// only one imported it would silently pick whichever was in scope. Naming them here makes the choice
// visible rather than accidental.
using GradientPlacement = Darkraise.Imaging.Ops.Paint.GradientPlacement;
using GradientSpec = Darkraise.Imaging.Ops.Paint.GradientSpec;

namespace Darkraise.Imaging.Tests.Paint;

/// <summary>
/// The gradient tool's command (FR-TOOL-06). The colour maths is <c>GradientSampler</c>'s and has been
/// complete since S7-12c — already proven in production, since the same sampler renders gradient-filled
/// shape layers — so these tests are about what the COMMAND adds: that the ramp lands in document
/// coordinates, that the alpha track reaches the composite, and that the dither is deterministic.
/// </summary>
public sealed class GradientFillTests
{
    private const int T = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static ulong Pack8(byte b, byte g, byte r, byte a) =>
        (ulong)b | ((ulong)g << 8) | ((ulong)r << 16) | ((ulong)a << 24);

    private static (EngineRuntime Engine, Document Doc, LayerId Layer) Flat(
        SizeI size,
        ColorRgba ground
    )
    {
        var engine = NewEngine();
        var content = TileSurface.CreateUniform(
            size,
            TileFormat.Bgra8,
            Pack8(ground.B, ground.G, ground.R, ground.A),
            engine.Store
        );
        var layerId = new LayerId(1);
        var layer = new RasterLayer(
            new LayerCommon(
                layerId,
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            content,
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            size,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            DocumentSelection.Empty,
            null,
            0
        );
        return (engine, new Document(engine, DocumentId.New(), rev0), layerId);
    }

    private static (int B, int G, int R, int A) ReadPixel(Document doc, LayerId id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        using var lease = layer.Surface.ReadTile(new TileIndex(x / T, y / T));
        int i = (((y % T) * T) + (x % T)) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static GradientSpec TwoStops(ColorRgba from, ColorRgba to) =>
        new([new ColorStop(0f, from, 0.5f), new ColorStop(1f, to, 0.5f)], []);

    private static GradientPlacement Linear(PointD start, PointD end, bool dither = false) =>
        new()
        {
            Shape = GradientShape.Linear,
            Start = start,
            End = end,
            Units = GradientUnits.Document,
            Dither = dither,
        };

    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba White = new(255, 255, 255, 255);

    /// <summary>
    /// The ramp runs in DOCUMENT coordinates, between the two points the drag named. Sampling is at the
    /// pixel CENTRE, so the first pixel sits a half-pixel along the ramp rather than exactly on the
    /// first stop — which is why the near end is asserted as a bound rather than as an equality.
    /// </summary>
    [Fact]
    public async Task ALinearRampRunsBetweenTheTwoDraggedPoints()
    {
        var (engine, doc, layer) = Flat(new SizeI(16, 8), White);
        await using var _ = engine;

        var result = await doc.ExecuteAsync(
            new GradientFillCommand(
                layer,
                TwoStops(Black, White),
                Linear(new PointD(0, 0), new PointD(15, 0)),
                1f
            ),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        int near = ReadPixel(doc, layer, 0, 4).R;
        int mid = ReadPixel(doc, layer, 7, 4).R;
        int far = ReadPixel(doc, layer, 15, 4).R;
        Assert.InRange(near, 0, 20); // a half-pixel along a black-to-white ramp
        Assert.Equal(255, far); // at or past the end stop, clamped
        Assert.InRange(mid, near + 1, far - 1); // strictly between: it is a ramp, not two blocks
        // The ramp runs along the drag axis and NOT across it.
        Assert.Equal(ReadPixel(doc, layer, 7, 0), ReadPixel(doc, layer, 7, 7));
    }

    [Fact]
    public async Task ARadialRampRunsOutwardFromItsCentre()
    {
        var (engine, doc, layer) = Flat(new SizeI(16, 8), White);
        await using var _ = engine;

        var placement = Linear(new PointD(8, 4), new PointD(16, 4)) with
        {
            Shape = GradientShape.Radial,
        };
        var result = await doc.ExecuteAsync(
            new GradientFillCommand(layer, TwoStops(Black, White), placement, 1f),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        int centre = ReadPixel(doc, layer, 8, 4).R;
        int middle = ReadPixel(doc, layer, 12, 4).R;
        int rim = ReadPixel(doc, layer, 15, 4).R;
        Assert.InRange(centre, 0, 25);
        Assert.InRange(middle, centre + 1, rim - 1);
        // Radial means the same distance in ANY direction reads the same — but the equidistant pair
        // has to be chosen in the space the sampler actually works in. Pixels are sampled at their
        // CENTRES, so pixel (11,4) sits at (11.5,4.5), which is sqrt(3.5^2 + 0.5^2) from the centre at
        // (8,4); pixel (8,0) sits at (8.5,0.5), which is sqrt(0.5^2 + 3.5^2) — the same distance. The
        // naive pair (12,4) and (8,0) is NOT equidistant once the half-pixel offsets are counted.
        Assert.Equal(ReadPixel(doc, layer, 11, 4).R, ReadPixel(doc, layer, 8, 0).R);
    }

    /// <summary>
    /// The alpha track is INDEPENDENT of the colour track and multiplies into the composite. A gradient
    /// whose colour is black end to end but whose alpha runs 1 to 0 must leave the far end showing the
    /// ground — an implementation that ignored the alpha stops would paint it black and pass every
    /// colour assertion above.
    /// </summary>
    [Fact]
    public async Task TheAlphaTrackFadesTheFillOutWithoutChangingItsColour()
    {
        var (engine, doc, layer) = Flat(new SizeI(16, 8), White);
        await using var _ = engine;

        var spec = new GradientSpec(
            [new ColorStop(0f, Black, 0.5f), new ColorStop(1f, Black, 0.5f)],
            [new AlphaStop(0f, 1f, 0.5f), new AlphaStop(1f, 0f, 0.5f)]
        );

        var result = await doc.ExecuteAsync(
            new GradientFillCommand(layer, spec, Linear(new PointD(0, 0), new PointD(15, 0)), 1f),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.InRange(ReadPixel(doc, layer, 0, 4).R, 0, 20); // opaque black end
        Assert.Equal((255, 255, 255, 255), ReadPixel(doc, layer, 15, 4)); // fully faded: the ground
        Assert.InRange(ReadPixel(doc, layer, 7, 4).R, 100, 160); // half faded: grey
    }

    /// <summary>
    /// Determinism, which the whole integer path exists for. The same command twice must produce
    /// byte-identical pixels — and the dither must actually DO something, or "deterministic" would be
    /// satisfied by never dithering at all.
    ///
    /// <para>A slow ramp: four levels across sixty-four pixels, so almost every pixel carries a
    /// sub-LSB fraction for the dither to act on. A black-to-white ramp would quantize identically with
    /// and without it over most of its length.</para>
    /// </summary>
    [Fact]
    public async Task TheDitherIsDeterministicAndActuallyChangesPixels()
    {
        var size = new SizeI(64, 4);
        var subtle = TwoStops(Black, new ColorRgba(4, 4, 4, 255));
        var run = Linear(new PointD(0, 0), new PointD(63, 0), dither: true);

        var (e1, first, l1) = Flat(size, White);
        await using var _ = e1;
        var (e2, second, l2) = Flat(size, White);
        await using var __ = e2;
        var (e3, plain, l3) = Flat(size, White);
        await using var ___ = e3;

        Assert.True(
            (
                await first.ExecuteAsync(new GradientFillCommand(l1, subtle, run, 1f), null, Ct)
            ).Succeeded
        );
        Assert.True(
            (
                await second.ExecuteAsync(new GradientFillCommand(l2, subtle, run, 1f), null, Ct)
            ).Succeeded
        );
        Assert.True(
            (
                await plain.ExecuteAsync(
                    new GradientFillCommand(l3, subtle, run with { Dither = false }, 1f),
                    null,
                    Ct
                )
            ).Succeeded
        );

        bool anyDifference = false;
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x < size.Width; x++)
        {
            Assert.Equal(ReadPixel(first, l1, x, y), ReadPixel(second, l2, x, y));
            if (ReadPixel(first, l1, x, y) != ReadPixel(plain, l3, x, y))
                anyDifference = true;
        }
        Assert.True(
            anyDifference,
            "the dithered and undithered runs are identical — the dither flag reached nothing"
        );
    }
}
