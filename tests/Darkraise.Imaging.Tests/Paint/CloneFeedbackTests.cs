using Darkraise.Imaging;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

// Paints vertical stripes 16 px wide, alternating dark and light, over the whole bottom layer.
file sealed class StripesCommand : DocumentCommand
{
    public override string DisplayName => "Stripes";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        for (int ty = 0; ty < node.Surface.TilesY; ty++)
        for (int tx = 0; tx < node.Surface.TilesX; tx++)
        {
            var span = w.GetTileSpan(new TileIndex(tx, ty));
            for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                byte v = ((tx * 256 + x) / 16 % 2 == 0) ? (byte)0x20 : (byte)0xE0;
                int i = ((y << 8) | x) * 4;
                span[i] = v;
                span[i + 1] = v;
                span[i + 2] = v;
                span[i + 3] = 0xFF;
            }
        }
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkWholeCanvas();
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset))
        );
    }
}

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

public sealed class CloneFeedbackTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<Document> StripedDoc(EngineRuntime e)
    {
        var doc = await e.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        Assert.True((await doc.ExecuteAsync(new StripesCommand(), ct: Ct)).Succeeded);
        return doc;
    }

    // Source 60 px left of the destination, so every dab after the first reads pixels the stroke has
    // already painted — stripes in the baseline, cloned stripes in a preview.
    private static BrushStrokeDescriptor Clone(Document doc) =>
        new()
        {
            Tool = BrushToolKind.CloneStamp,
            Target = new PaintTarget(
                doc.CurrentRevision.Root.Children[0].Id,
                PaintTargetKind.LayerPixels
            ),
            CloneOptions = new CloneOptions(
                new PointD(40, 256),
                null,
                Aligned: true,
                SampleAllLayers: true
            ),
            Brush = new BrushParameters
            {
                DiameterPx = 30,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
            },
        };

    private static readonly (double X, double Y)[] Path =
    [
        (100, 256),
        (140, 256),
        (180, 256),
        (220, 256),
        (260, 256),
        (300, 256),
        (340, 256),
        (380, 256),
    ];

    private static StrokePoint At((double X, double Y) p) =>
        new(new PointD(p.X, p.Y), 1f, PointerKind.Mouse, 0);

    private static byte[] Pixels(Document doc)
    {
        var surface = ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface;
        var all = new List<byte>();
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            all.AddRange(lease.Pixels.ToArray());
        }
        return [.. all];
    }

    // The shared cache holds a preview's pixels once a render composites it, and its hit path does not
    // check revisions. A clone that sampled through it would read the stroke's own in-flight output.
    [Fact]
    public async Task AClone_NeverSamplesItsOwnPreview_EvenWhenThePreviewHasBeenRendered()
    {
        await using var e = NewEngine();

        var withPreviews = await StripedDoc(e);
        using (var s = withPreviews.BeginBrushStroke(Clone(withPreviews)))
        {
            foreach (var point in Path)
            {
                s.Update(InteractiveInput.Stroke(At(point)));
                await ((InteractiveSession)s).WaitForIdleForTests();
                using var pin = withPreviews.PinForComposite(); // render the preview into the shared cache
                using (
                    withPreviews.Composite.ReadCompositeRegion(
                        pin.Revision,
                        pin.Stamp,
                        new RectI(0, 0, 512, 512),
                        ct: Ct
                    )
                ) { }
            }
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        var reference = await StripedDoc(e);
        var baseline = reference.Revisions.Pin();
        var compositor = new Compositor(new LayerTreeCompositeProvider(), e.Store);
        var handler = BrushStrokeHandler.Create(
            baseline,
            new CompositeSampler(compositor),
            Clone(reference),
            compositor
        );
        var ctx = new InteractiveContext(e.Store, baseline);
        foreach (var point in Path)
            handler.OnUpdate(InteractiveInput.Stroke(At(point)), ctx);
        Assert.True(
            (
                await reference.ExecuteAsync(
                    new HandlerCommit(handler),
                    HistoryEntryKind.Session,
                    Ct
                )
            ).Succeeded
        );
        handler.Dispose();
        baseline.Release();

        Assert.True(
            Pixels(withPreviews).SequenceEqual(Pixels(reference)),
            "the clone sampled its own rendered preview"
        );
    }
}
