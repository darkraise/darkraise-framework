using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

// The commit a session would run, replicated so these tests can drive a handler without a session.
file sealed class HandlerCommit(BrushStrokeHandler handler) : DocumentCommand
{
    public override string DisplayName => "Stroke";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var surface = handler.Commit(ctx, out var delta);
        ctx.RecordDelta(delta);
        return handler.Fold(ctx, surface);
    }
}

public sealed class StrokePreviewBuildTests
{
    private static readonly LayerId Background = new(1);
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Red = new(255, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Document BlackDoc(
        EngineRuntime e,
        int size,
        ColorDepth depth = ColorDepth.Bpc8,
        LayerLocks locks = LayerLocks.None,
        MaskSurface? selection = null
    )
    {
        var canvas = new SizeI(size, size);
        var format = DepthMath.ToTileFormat(depth, TileChannels.Bgra);
        ulong black = depth == ColorDepth.Bpc8 ? 0xFF000000ul : 0xFFFF_0000_0000_0000ul;
        var layer = new RasterLayer(
            new LayerCommon(
                Background,
                "L1",
                true,
                1f,
                1f,
                BlendMode.Normal,
                locks,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            TileSurface.CreateUniform(canvas, format, black, e.Store),
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var sel = selection is null
            ? DocumentSelection.Empty
            : new DocumentSelection(SelectionState.FromMask(selection, 1), null, null);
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
            sel,
            null,
            0
        );
        return new Document(e, DocumentId.New(), rev0);
    }

    private sealed class Probe(
        EngineRuntime e,
        Document doc,
        DocumentRevision baseline,
        BrushStrokeHandler handler
    ) : IDisposable
    {
        // Parameters copied into fields rather than captured: a primary-constructor parameter used both
        // in an initializer and in a member is warning CS9124, an error under this repo's build.
        private readonly TileStore _store = e.Store;
        private readonly InteractiveContext _ctx = new(e.Store, baseline);

        public Document Doc { get; } = doc;
        public DocumentRevision Baseline { get; } = baseline;
        public BrushStrokeHandler Handler { get; } = handler;

        public void Stroke(params (double X, double Y)[] points)
        {
            foreach (var (x, y) in points)
                Handler.OnUpdate(
                    InteractiveInput.Stroke(
                        new StrokePoint(new PointD(x, y), 1f, PointerKind.Mouse, 0)
                    ),
                    _ctx
                );
        }

        public async Task Preview()
        {
            var command =
                Handler.BuildPreviewCommand(_store)
                ?? throw new InvalidOperationException("no preview was due");
            await Doc.PreviewInteractiveAsync(command, Baseline, CancellationToken.None);
        }

        public async Task Commit() =>
            Assert.True(
                (
                    await Doc.ExecuteAsync(new HandlerCommit(Handler), HistoryEntryKind.Session, Ct)
                ).Succeeded
            );

        public void Dispose()
        {
            Handler.Dispose();
            Baseline.Release();
        }
    }

    private static Probe Begin(EngineRuntime e, Document doc, BrushStrokeDescriptor d)
    {
        var baseline = doc.Revisions.Pin();
        return new Probe(e, doc, baseline, BrushStrokeHandler.Create(baseline, doc.Composite, d));
    }

    private static TileSurface Target(Document doc, bool mask) =>
        mask
            ? doc.CurrentRevision.FindLayer(Background)!.Mask!.Surface.Surface
            : ((RasterLayer)doc.CurrentRevision.FindLayer(Background)!).Surface;

    private static Dictionary<TileIndex, byte[]> Snapshot(TileSurface s)
    {
        var tiles = new Dictionary<TileIndex, byte[]>();
        for (int ty = 0; ty < s.TilesY; ty++)
        for (int tx = 0; tx < s.TilesX; tx++)
        {
            var t = new TileIndex(tx, ty);
            // A mask added as RevealAll is a storeless uniform surface, which ReadTile cannot lease.
            if (s.TryGetUniform(t, out var uniform))
            {
                var bytes = new byte[s.Format.BytesPerTile];
                TileSurface.FillUniform(bytes, s.Format, uniform);
                tiles[t] = bytes;
                continue;
            }
            using var lease = s.ReadTile(t);
            tiles[t] = lease.Pixels.ToArray();
        }
        return tiles;
    }

    private static BrushStrokeDescriptor Descriptor(
        BrushToolKind tool,
        float stabilization = 0f,
        PaintTargetKind target = PaintTargetKind.LayerPixels
    ) =>
        new()
        {
            Tool = tool,
            Target = new PaintTarget(Background, target),
            Foreground = White,
            Background = Red,
            CloneOptions =
                tool == BrushToolKind.CloneStamp
                    ? new CloneOptions(
                        new PointD(300, 60),
                        null,
                        Aligned: true,
                        SampleAllLayers: true
                    )
                    : null,
            Brush = new BrushParameters
            {
                DiameterPx = 40,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
                Stabilization = stabilization,
            },
        };

    private static readonly (double, double)[] Diagonal =
    [
        (60, 60),
        (160, 160),
        (260, 260),
        (360, 360),
        (460, 460),
        (560, 560),
        (660, 660),
        (760, 760),
        (860, 860),
        (960, 960),
    ];

    // The preview never calls Finish, so the committed stroke is the last preview plus the tail — the
    // held-back spline segment and the stabilizer catching up. Everywhere else the two are identical,
    // because both composite the same coverage from the same baseline.
    private static async Task AssertPreviewEqualsCommitOutsideTheTail(
        EngineRuntime e,
        Document doc,
        BrushStrokeDescriptor d,
        bool mask
    )
    {
        var untouched = Snapshot(Target(doc, mask));
        using var p = Begin(e, doc, d);
        p.Stroke(Diagonal);
        await p.Preview();
        var preview = Snapshot(Target(doc, mask));
        await p.Commit();
        var committed = Snapshot(Target(doc, mask));

        var tail = p.Handler.TailTilesForTests.ToHashSet();
        Assert.NotEmpty(tail);
        var compared = preview.Keys.Where(t => !tail.Contains(t)).ToArray();
        Assert.Contains(compared, t => !preview[t].SequenceEqual(untouched[t])); // the preview painted
        foreach (var t in compared)
            Assert.True(
                preview[t].SequenceEqual(committed[t]),
                $"tile {t} differs between the last preview and the commit"
            );
    }

    [Theory]
    [InlineData(BrushToolKind.Brush, ColorDepth.Bpc8, 0f, LayerLocks.None)]
    [InlineData(BrushToolKind.Brush, ColorDepth.Bpc16, 0f, LayerLocks.None)]
    [InlineData(BrushToolKind.Brush, ColorDepth.Bpc8, 0.5f, LayerLocks.None)]
    [InlineData(BrushToolKind.Pencil, ColorDepth.Bpc8, 0f, LayerLocks.None)]
    [InlineData(BrushToolKind.Eraser, ColorDepth.Bpc8, 0f, LayerLocks.None)]
    [InlineData(BrushToolKind.Eraser, ColorDepth.Bpc8, 0f, LayerLocks.Transparency)]
    [InlineData(BrushToolKind.Eraser, ColorDepth.Bpc16, 0f, LayerLocks.None)]
    [InlineData(BrushToolKind.CloneStamp, ColorDepth.Bpc8, 0f, LayerLocks.None)]
    [InlineData(BrushToolKind.CloneStamp, ColorDepth.Bpc16, 0f, LayerLocks.None)]
    public async Task TheLastPreview_EqualsTheCommit_OutsideTheTail(
        BrushToolKind tool,
        ColorDepth depth,
        float stabilization,
        LayerLocks locks
    )
    {
        await using var e = NewEngine();
        var doc = BlackDoc(e, 1024, depth, locks);
        await AssertPreviewEqualsCommitOutsideTheTail(
            e,
            doc,
            Descriptor(tool, stabilization),
            false
        );
    }

    [Fact]
    public async Task AMaskStrokePreview_EqualsItsCommit_OutsideTheTail()
    {
        await using var e = NewEngine();
        var doc = BlackDoc(e, 1024);
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new AddLayerMaskCommand(Background, new MaskInitialContent.RevealAll()),
                    ct: Ct
                )
            ).Succeeded
        );
        var d = Descriptor(BrushToolKind.Brush, target: PaintTargetKind.LayerMask) with
        {
            Foreground = new ColorRgba(0, 0, 0, 255),
        };
        await AssertPreviewEqualsCommitOutsideTheTail(e, doc, d, true);
    }

    [Fact]
    public async Task APreviewUnderAPartialSelection_EqualsItsCommit()
    {
        await using var e = NewEngine();
        var doc = BlackDoc(
            e,
            1024,
            selection: MaskSurface.CreateUniform(new SizeI(1024, 1024), 128)
        );
        await AssertPreviewEqualsCommitOutsideTheTail(
            e,
            doc,
            Descriptor(BrushToolKind.Brush),
            false
        );
    }

    // Every preview re-composites a changed tile from the BASELINE with the stroke's whole coverage, so
    // however many previews revisit the same pixels, none exceeds the opacity. Several previews whose
    // dabs overlap the same tiles are what let this catch a preview seeded from the previous preview.
    [Fact]
    public async Task OverlappingPreviews_NeverExceedTheOpacity()
    {
        await using var e = NewEngine();
        var doc = BlackDoc(e, 128);
        var d = Descriptor(BrushToolKind.Brush) with
        {
            Brush = new BrushParameters
            {
                DiameterPx = 40,
                Hardness = 1,
                Opacity = 0.5f,
                Flow = 1f,
                SpacingFraction = 0.1f,
            },
        };
        using var p = Begin(e, doc, d);
        for (int pass = 0; pass < 8; pass++)
        {
            p.Stroke((56, 64), (72, 64), (56, 64));
            await p.Preview();
            Assert.True(MaxChannel(doc, 64, 64) <= 128 + 1, $"preview {pass} exceeded 50%");
        }
        await p.Commit();
        Assert.True(MaxChannel(doc, 64, 64) <= 128 + 1, "the commit exceeded 50%");
    }

    private static int MaxChannel(Document doc, int x, int y)
    {
        using var lease = Target(doc, false).ReadTile(new TileIndex(x >> 8, y >> 8));
        int i = (((y & 255) << 8) | (x & 255)) * 4;
        var px = lease.Pixels;
        return Math.Max(px[i], Math.Max(px[i + 1], px[i + 2]));
    }
}
