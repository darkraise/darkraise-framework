using System.Collections.Immutable;
using System.IO.Compression;
using System.Text.Json;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Vector;
using OpsPaint = Darkraise.Imaging.Ops.Paint;

namespace Darkraise.Imaging.Testing;

internal static class TestDocs
{
    internal static LayerCommon Common(
        uint id,
        string name,
        BlendMode blend = BlendMode.Normal,
        float opacity = 1f,
        LayerLocks locks = LayerLocks.None,
        bool clip = false,
        LayerMask? mask = null,
        LayerEffectStack? effects = null
    ) => new(new LayerId(id), name, true, opacity, 1f, blend, locks, clip, mask, effects ?? LayerEffectStack.Empty, 0);

    internal static TileSurface Paint(TileStore store, SizeI size, TileFormat format, byte fill, List<TileDeltaSet> deltas)
    {
        var baseSurface = TileSurface.CreateUniform(size, format, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        writer.GetTileSpan(new TileIndex(0, 0)).Fill(fill);
        var surface = writer.Complete(out var delta);
        deltas.Add(delta);
        return surface;
    }

    // Paints ONE additional tile of layer "B" (TwoLayerRgb8's id=2) on top of an existing revision,
    // producing a new COW revision via a real SurfaceWriter edit — its OTHER tiles keep their original
    // TileRef identity, which is exactly the invariant the recovery store's incremental diff (doc 11)
    // depends on holding for a genuine edit, not just a hand-rolled surface swap.
    internal static DocumentRevision PaintOneTile(TileStore store, DocumentRevision revision, TileIndex tile, byte fill = 0xAB)
    {
        var layer = (RasterLayer)revision.FindLayer(new LayerId(2))!;
        using var writer = new SurfaceWriter(layer.Surface, store);
        writer.GetTileSpan(tile).Fill(fill);
        var surface = writer.Complete(out var delta);
        var newRoot = TreeOps.Replace(revision.Root, layer.Id, layer.WithSurface(surface, layer.Offset));
        var next = new DocumentRevision(
            new RevisionId(revision.Id.Value + 1),
            revision.CanvasSize,
            revision.Ppi,
            revision.Depth,
            revision.ColorType,
            revision.Profile,
            newRoot,
            revision.AlphaChannels,
            revision.Guides,
            revision.Metadata,
            revision.Selection,
            revision.Develop,
            revision.ContentVersion + 1
        );
        delta.ReleaseAfters();
        delta.Dispose();
        return next;
    }

    // group{ raster A (uniform), raster B (painted) } — the brief's baseline document.
    internal static (TileStore Store, DocumentRevision Revision) TwoLayerRgb8(int px)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(px, px);
        var deltas = new List<TileDeltaSet>();
        var surfaceA = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        var surfaceB = Paint(store, size, TileFormat.Bgra8, 0x7F, deltas);
        var a = new RasterLayer(Common(1, "A"), surfaceA, new PointI(0, 0));
        var b = new RasterLayer(Common(2, "B"), surfaceB, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(a, b));
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), size, 72.0, ColorDepth.Bpc8, ColorProfileId.SRgb, root);
        foreach (var d in deltas)
        {
            d.ReleaseAfters();
            d.Dispose();
        }
        return (store, revision);
    }

    // Every node kind, mask+effects+locks, guides, a named alpha channel, and either colour depth.
    internal static (TileStore Store, DocumentRevision Revision) KitchenSink(ColorDepth depth)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(512, 512);
        var format = DepthMath.ToTileFormat(depth, TileChannels.Bgra);
        var deltas = new List<TileDeltaSet>();

        var backgroundSurface = Paint(store, size, format, 0x5A, deltas);
        var alphaSurface = Paint(store, size, TileFormat.Alpha8, 0x33, deltas);
        // A moved, smaller-than-canvas raster (mirrors a crop/paste/float result): its surface is 300x200 on a
        // 512x512 canvas and it sits at a non-zero offset, so the surface table and the offset must both
        // survive the round-trip or the sub-canvas surface would inflate and break the fixpoint.
        var movedSurface = Paint(store, new SizeI(300, 200), format, 0x22, deltas);

        var mask = new LayerMask(
            MaskSurface.CreateUniform(size, 128),
            200,
            new PointI(5, 7),
            enabled: true,
            linkedToLayer: false
        );
        var effects = new LayerEffectStack(
            ImmutableArray.Create<LayerEffect>(
                new DropShadowEffect(
                    new ColorRgba(0, 0, 0, 255),
                    0.75f,
                    5.0,
                    135.0,
                    4.0,
                    0.2f,
                    BlendMode.Multiply,
                    Enabled: true
                ),
                new OuterGlowEffect(new ColorRgba(255, 255, 0, 255), 0.5f, 6.0, 0.3f, BlendMode.Screen, Enabled: false),
                new StrokeEffect(
                    new SolidPaint(new ColorRgba(255, 0, 0, 255)),
                    3.0,
                    StrokeAlignment.Outside,
                    BlendMode.Normal,
                    1.0f,
                    Enabled: true
                )
            )
        );

        var background = new RasterLayer(
            Common(1, "bg", mask: mask, effects: effects, locks: LayerLocks.Transparency | LayerLocks.Position),
            backgroundSurface,
            new PointI(0, 0)
        );

        var text = new TextContent
        {
            Kind = TextKind.Paragraph,
            Text = "Hello runs",
            Style = new TextStyle
            {
                FontFamily = "Segoe UI",
                Weight = new FontWeight(700),
                Style = FontStyle.Italic,
                SizePt = 18,
                Color = new ColorRgba(10, 20, 30, 255),
                Alignment = TextAlignment.Center,
                LineHeightFactor = 1.2,
                TrackingPerMille = 5,
            },
            Runs = ImmutableArray.Create(
                new StyleRun(
                    0,
                    5,
                    new RunStyleOverrides("Arial", new FontWeight(400), FontStyle.Normal, 12, new ColorRgba(1, 2, 3, 4), 2.0, 1.0)
                ),
                new StyleRun(6, 4, new RunStyleOverrides(null, null, null, null, null, null, null))
            ),
            Anchor = new PointD(3, 4),
            BoxSize = new SizeD(100, 50),
        };

        var stroke = new ShapeStroke(
            new GradientPaint(
                new OpsPaint.GradientSpec(
                    ImmutableArray.Create(
                        new OpsPaint.ColorStop(0f, new ColorRgba(255, 0, 0, 255), 0.5f),
                        new OpsPaint.ColorStop(1f, new ColorRgba(0, 0, 255, 255), 0.5f)
                    ),
                    ImmutableArray.Create(new OpsPaint.AlphaStop(0f, 1f, 0.5f), new OpsPaint.AlphaStop(1f, 0.5f, 0.5f))
                ),
                new OpsPaint.GradientPlacement
                {
                    Shape = OpsPaint.GradientShape.Linear,
                    Start = new PointD(0, 0),
                    End = new PointD(10, 10),
                    Units = OpsPaint.GradientUnits.Document,
                    Scale = 1f,
                }
            ),
            2.5,
            StrokeAlignment.Center,
            ImmutableArray.Create(4.0, 2.0),
            1.0
        );
        var shape = new ShapeContent(
            new LineGeometry(
                new PointD(10, 10),
                new PointD(100, 100),
                new ArrowheadSpec(ArrowheadKind.Triangle, 3, 2),
                new ArrowheadSpec(ArrowheadKind.Open, 2, 1.5)
            ),
            Fill: null,
            Stroke: stroke,
            Matrix3x2D.Identity
        );

        var curves = new CurvesParameters(
            new CurveDefinition(ImmutableArray.Create(new PointD(0, 0), new PointD(0.5, 0.6), new PointD(1, 1))),
            Red: null,
            Green: null,
            Blue: null
        );

        var fill = new FillContent.GradientFill(
            new FillGradientSpec(
                ImmutableArray.Create(
                    new GradientStop(0f, new ColorRgba(0, 0, 0, 255)),
                    new GradientStop(1f, new ColorRgba(255, 255, 255, 255))
                ),
                GradientKind.Radial
            ),
            new FillGradientPlacement(new PointD(1, 2), new PointD(3, 4))
        );

        var group = new GroupLayer(
            Common(2, "grp", blend: BlendMode.Normal, opacity: 0.5f, clip: true),
            ImmutableArray.Create<LayerNode>(
                new TextLayer(Common(3, "txt"), text),
                new ShapeLayer(Common(4, "shp"), shape),
                new AdjustmentLayer(Common(5, "adj"), AdjustmentKind.Curves, curves)
            )
        );

        var moved = new RasterLayer(Common(10, "moved"), movedSurface, new PointI(100, 50));

        var root = GroupLayer
            .NewRoot(size)
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    background,
                    group,
                    new FillLayer(Common(6, "fill"), fill),
                    new PlacedLayer(Common(7, "placed"), PlacedContent.Empty),
                    new LinkedLayer(Common(8, "linked"), PlacedContent.Empty, @"C:\refs\logo.png"),
                    new LiveFilterLayer(Common(9, "lf"), LiveFilterContent.Empty),
                    moved
                )
            );

        var channels = ImmutableArray.Create(new AlphaChannel(new ChannelId(42), "Spot", MaskSurface.FromSurface(alphaSurface)));
        var guides = ImmutableArray.Create(
            new Guide(new GuideId(1), GuideOrientation.Horizontal, 100.5),
            new Guide(new GuideId(2), GuideOrientation.Vertical, 200.25)
        );

        var revision = new DocumentRevision(
            new RevisionId(7),
            size,
            300.0,
            depth,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            channels,
            guides,
            DocumentMetadata.Empty,
            DocumentSelection.Empty,
            develop: null,
            contentVersion: 0
        );

        foreach (var d in deltas)
        {
            d.ReleaseAfters();
            d.Dispose();
        }
        return (store, revision);
    }

    // A structurally valid .dfp container whose manifest demands a newer reader (doc 10 §Versioning
    // policy): the minReader gate must reject it before any tile work.
    internal static MemoryStream DfpBytesWithMinReader(int minReader)
    {
        var manifest = new DfpManifest
        {
            MinReader = minReader,
            Canvas = new DfpCanvas(64, 64, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
                Children = ImmutableArray<DfpNodeDto>.Empty,
            },
            TileMap = new DfpTileMap(ImmutableArray<DfpTileEntry>.Empty),
        };

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var e = zip.CreateEntry("mimetype", CompressionLevel.NoCompression).Open())
                e.Write("application/x-darkfoto"u8);
            using (var e = zip.CreateEntry("manifest.json", CompressionLevel.Optimal).Open())
                JsonSerializer.Serialize(e, manifest, DfpJsonContext.Default.DfpManifest);
        }
        ms.Position = 0;
        return ms;
    }
}
