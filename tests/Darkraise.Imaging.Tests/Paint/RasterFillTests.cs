using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

/// <summary>
/// Filling raster pixels through the selection (FR-SEL-01). <c>RasterFill</c> is the one place the
/// coverage lerp, the depth handling and the copy-on-write discipline live, and every one of them fails
/// silently: a wrong lerp makes a feathered edge hard, a wrong depth makes a 16-bit document drift, and
/// a wrong copy-on-write costs memory nobody can see.
///
/// <para>Fixtures follow <c>ClearSelectionTests</c>: a STAIRCASE mask carrying one half-covered pixel,
/// so its tight bounds are the whole canvas while most of the canvas is unselected. An implementation
/// that filled the bounding box, or that treated any non-zero coverage as full, fails rather than
/// passes.</para>
/// </summary>
public sealed class RasterFillTests
{
    private const int T = TileFormat.TileSize;

    /// <summary>An OPAQUE ground. Several assertions below are only true over one — see the comment on
    /// <see cref="AUniformSelectionMatchesAWholeLayerFillAtThatAlpha"/>.</summary>
    private static readonly ColorRgba White = new(255, 255, 255, 255);

    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static LayerCommon Common(uint id, LayerLocks locks = LayerLocks.None) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            1f,
            1f,
            BlendMode.Normal,
            locks,
            false,
            null,
            LayerEffectStack.Empty,
            id
        );

    private static ulong Pack(ColorRgba c) =>
        (ulong)c.B | ((ulong)c.G << 8) | ((ulong)c.R << 16) | ((ulong)c.A << 24);

    private static ulong Pack16(ColorRgba c) =>
        (ulong)(ushort)(c.B * 257)
        | ((ulong)(ushort)(c.G * 257) << 16)
        | ((ulong)(ushort)(c.R * 257) << 32)
        | ((ulong)(ushort)(c.A * 257) << 48);

    private static RasterLayer UniformRaster(
        uint id,
        ColorRgba color,
        SizeI size,
        TileStore store,
        PointI offset = default,
        LayerLocks locks = LayerLocks.None,
        bool is16 = false
    ) =>
        new(
            Common(id, locks),
            TileSurface.CreateUniform(
                size,
                is16 ? TileFormat.Bgra16 : TileFormat.Bgra8,
                is16 ? Pack16(color) : Pack(color),
                store
            ),
            offset
        );

    /// <inheritdoc cref="ClearSelectionTests"/>
    private static MaskSurface Staircase(SizeI size, TileStore store)
    {
        var baseSurface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x <= y; x++)
            span[y * T + x] = 255;
        span[1] = 128; // the half-covered pixel at (1,0), deliberately off the staircase
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        delta.Dispose();
        return mask;
    }

    private static Document DocWith(
        EngineRuntime engine,
        SizeI canvas,
        DocumentSelection selection,
        ColorDepth depth,
        params LayerNode[] layers
    )
    {
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(layers));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            canvas,
            72.0,
            depth,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );
        return new Document(engine, DocumentId.New(), rev0);
    }

    private static DocumentSelection NoSelection => DocumentSelection.Empty;

    private static DocumentSelection From(MaskSurface mask) =>
        new(SelectionState.FromMask(mask, 1), null, null);

    private static (int B, int G, int R, int A) ReadPixel(Document doc, uint id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(id))!;
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx / T, ly / T));
        int i = ((ly % T) * T + (lx % T)) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static (int B, int G, int R, int A) ReadPixel16(Document doc, uint id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(id))!;
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx / T, ly / T));
        var p = MemoryMarshal.Cast<byte, ushort>(lease.Pixels);
        int i = ((ly % T) * T + (lx % T)) * 4;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    [Fact]
    public async Task WithNoSelectionTheFillLandsTheColourExactly()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var doc = DocWith(
            engine,
            canvas,
            NoSelection,
            ColorDepth.Bpc8,
            UniformRaster(1, White, canvas, engine.Store)
        );

        var result = await doc.ExecuteAsync(
            new FillSelectionCommand(new LayerId(1), Black, 1f),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        // No selection reads as full coverage everywhere (doc 04 §Coverage contract), so every pixel
        // takes the fill and none of the coverage arithmetic is exercised.
        Assert.Equal((0, 0, 0, 255), ReadPixel(doc, 1, 0, 0));
        Assert.Equal((0, 0, 0, 255), ReadPixel(doc, 1, 7, 7));
    }

    /// <summary>
    /// FR-SEL-01's own acceptance clause: "a feathered-edge fill shows a smooth falloff". The
    /// half-covered pixel must land BETWEEN the ground and the fill — an implementation treating any
    /// non-zero coverage as full would put the fill colour there and pass every other assertion here.
    /// </summary>
    [Fact]
    public async Task AFeatheredEdgeLandsBetweenTheGroundAndTheFill()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var doc = DocWith(
            engine,
            canvas,
            From(Staircase(canvas, engine.Store)),
            ColorDepth.Bpc8,
            UniformRaster(1, White, canvas, engine.Store)
        );

        var result = await doc.ExecuteAsync(
            new FillSelectionCommand(new LayerId(1), Black, 1f),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        // Fully covered: the fill.
        Assert.Equal((0, 0, 0, 255), ReadPixel(doc, 1, 0, 0));
        Assert.Equal((0, 0, 0, 255), ReadPixel(doc, 1, 7, 7));
        // Inside the selection's BOUNDS, outside its shape: untouched.
        Assert.Equal((255, 255, 255, 255), ReadPixel(doc, 1, 7, 0));
        Assert.Equal((255, 255, 255, 255), ReadPixel(doc, 1, 4, 2));
        // Half covered (128): white 255 lerped toward black 0 by 128/255 — strictly between the two.
        var half = ReadPixel(doc, 1, 1, 0);
        Assert.InRange(half.R, 1, 254);
        Assert.Equal(half.R, half.G);
        Assert.Equal(half.R, half.B);
        Assert.Equal(255, half.A); // an opaque fill over an opaque ground stays opaque
    }

    /// <summary>
    /// The brush's own claim, now made of the fill: "a uniform-c selection equals painting at
    /// proportional opacity" (<c>PaintComposite</c>'s remarks).
    ///
    /// <para><b>The opaque backdrop is load-bearing.</b> Over transparency the two are NOT the same
    /// operation — the coverage lerp <c>O + (R−O)·c</c> drags the colour of transparent pixels, which is
    /// hidden but not absent, into the result, while a reduced-opacity source-over does not. Written
    /// without an opaque ground this test either fails a correct implementation or passes a wrong
    /// one.</para>
    ///
    /// <para>Asserted with a per-channel tolerance of one because the two routes round through
    /// different fixed-point denominators — 65535 for the opacity weight and 255 for the coverage lerp.
    /// Any real divergence in the order of operations is far larger than one level.</para>
    /// </summary>
    [Fact]
    public async Task AUniformSelectionMatchesAWholeLayerFillAtThatAlpha()
    {
        const byte C = 128;
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);

        var throughSelection = DocWith(
            engine,
            canvas,
            From(MaskSurface.CreateUniform(canvas, C)),
            ColorDepth.Bpc8,
            UniformRaster(1, White, canvas, engine.Store)
        );
        var throughOpacity = DocWith(
            engine,
            canvas,
            NoSelection,
            ColorDepth.Bpc8,
            UniformRaster(1, White, canvas, engine.Store)
        );

        Assert.True(
            (
                await throughSelection.ExecuteAsync(
                    new FillSelectionCommand(new LayerId(1), Black, 1f),
                    null,
                    Ct
                )
            ).Succeeded
        );
        Assert.True(
            (
                await throughOpacity.ExecuteAsync(
                    new FillSelectionCommand(new LayerId(1), Black, C / 255f),
                    null,
                    Ct
                )
            ).Succeeded
        );

        var bySelection = ReadPixel(throughSelection, 1, 3, 3);
        var byOpacity = ReadPixel(throughOpacity, 1, 3, 3);
        Assert.InRange(bySelection.R, byOpacity.R - 1, byOpacity.R + 1);
        Assert.InRange(bySelection.G, byOpacity.G - 1, byOpacity.G + 1);
        Assert.InRange(bySelection.B, byOpacity.B - 1, byOpacity.B + 1);
        Assert.InRange(bySelection.A, byOpacity.A - 1, byOpacity.A + 1);
        // ...and the fixture has to discriminate: a route that ignored both would leave white.
        Assert.InRange(bySelection.R, 1, 254);
    }

    [Fact]
    public async Task ASixteenBitDocumentFillsAtFullPrecision()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var doc = DocWith(
            engine,
            canvas,
            NoSelection,
            ColorDepth.Bpc16,
            UniformRaster(1, White, canvas, engine.Store, is16: true)
        );

        var result = await doc.ExecuteAsync(
            new FillSelectionCommand(new LayerId(1), Black, 1f),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        // 255 widens to 65535 exactly (×257), so an opaque fill lands on the rail rather than near it.
        Assert.Equal((0, 0, 0, 65535), ReadPixel16(doc, 1, 4, 4));
    }

    /// <summary>
    /// The copy-on-write rule <c>ClearSelectionCommand</c> records: a tile the coverage misses entirely
    /// is never cloned. <see cref="TileSurface.TryGetUniform"/> is what makes that observable — a cloned
    /// tile stops being uniform, so this is the rule itself rather than a proxy for it.
    /// </summary>
    [Fact]
    public async Task ATileTheCoverageMissesIsNeverCloned()
    {
        await using var engine = NewEngine();
        // Two tiles wide; the selection lives entirely in the first.
        var canvas = new SizeI(T * 2, T);
        var mask = Staircase(new SizeI(T * 2, T), engine.Store);
        var doc = DocWith(
            engine,
            canvas,
            From(mask),
            ColorDepth.Bpc8,
            UniformRaster(1, White, canvas, engine.Store)
        );

        var result = await doc.ExecuteAsync(
            new FillSelectionCommand(new LayerId(1), Black, 1f),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        var surface = ((RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!).Surface;
        Assert.False(
            surface.TryGetUniform(new TileIndex(0, 0), out _),
            "the covered tile should have been materialized by the fill"
        );
        Assert.True(
            surface.TryGetUniform(new TileIndex(1, 0), out ulong untouched),
            "a tile the coverage misses entirely must never be cloned"
        );
        Assert.Equal(Pack(White), untouched);
    }

    [Fact]
    public async Task AFillHonoursTheLayerOffset()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(16, 16);
        // A layer smaller than the canvas, placed away from the origin. Canvas (10,10) is layer (6,6).
        var doc = DocWith(
            engine,
            canvas,
            NoSelection,
            ColorDepth.Bpc8,
            UniformRaster(1, White, new SizeI(8, 8), engine.Store, offset: new PointI(4, 4))
        );

        var result = await doc.ExecuteAsync(
            new FillSelectionCommand(new LayerId(1), Black, 1f),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal((0, 0, 0, 255), ReadPixel(doc, 1, 10, 10));
    }

    [Fact]
    public async Task APixelLockedLayerRefuses()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var doc = DocWith(
            engine,
            canvas,
            NoSelection,
            ColorDepth.Bpc8,
            UniformRaster(1, White, canvas, engine.Store, locks: LayerLocks.Pixels)
        );

        var result = await doc.ExecuteAsync(
            new FillSelectionCommand(new LayerId(1), Black, 1f),
            null,
            Ct
        );

        Assert.False(result.Succeeded);
        Assert.Equal((255, 255, 255, 255), ReadPixel(doc, 1, 0, 0));
    }

    private sealed class HalfTransparentRed : IFillSource
    {
        public void Sample16(
            double docX,
            double docY,
            out int r16,
            out int g16,
            out int b16,
            out int a16
        )
        {
            r16 = 65535;
            g16 = 0;
            b16 = 0;
            a16 = 32768;
        }
    }

    private sealed class ReplaceFillCommand(LayerId target, IFillSource source) : DocumentCommand
    {
        public override string DisplayName => "Replace";

        protected internal override DocumentRevision Apply(CommandContext ctx)
        {
            var layer = (RasterLayer)ctx.Revision.FindLayer(target)!;
            var filled = RasterFill
                .Apply(ctx, layer, null, 1f, source, dither: false, FillComposite.Replace)!
                .Value;
            var root = TreeOps.Replace(
                ctx.Revision.Root,
                layer.Id,
                layer.WithSurface(filled.Surface, layer.Offset)
            );
            return ctx.With(root: root);
        }
    }

    /// <summary>
    /// Content-aware fill's replace mode: the source's colour AND alpha take the pixel's place. Over would
    /// have composited half-transparent red onto white, an opaque pink; a synthesized background with
    /// partial alpha would then show the removed object through it.
    /// </summary>
    [Fact]
    public async Task ReplaceModeWritesTheSourceAlphaInsteadOfCompositing()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var doc = DocWith(
            engine,
            canvas,
            NoSelection,
            ColorDepth.Bpc16,
            UniformRaster(1, White, canvas, engine.Store, is16: true)
        );

        var result = await doc.ExecuteAsync(
            new ReplaceFillCommand(new LayerId(1), new HalfTransparentRed()),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal((0, 0, 65535, 32768), ReadPixel16(doc, 1, 3, 3));
    }

    [Fact]
    public async Task ReplaceModeLerpsBySelectionCoverage()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(8, 8);
        var doc = DocWith(
            engine,
            canvas,
            From(Staircase(canvas, engine.Store)),
            ColorDepth.Bpc16,
            UniformRaster(1, White, canvas, engine.Store, is16: true)
        );

        await doc.ExecuteAsync(
            new ReplaceFillCommand(new LayerId(1), new HalfTransparentRed()),
            null,
            Ct
        );

        // (1,0) is half covered: alpha lands halfway between 65535 and 32768.
        var (_, _, _, a) = ReadPixel16(doc, 1, 1, 0);
        Assert.InRange(a, 49000, 49300);
        Assert.Equal((65535, 65535, 65535, 65535), ReadPixel16(doc, 1, 7, 0));
    }
}
