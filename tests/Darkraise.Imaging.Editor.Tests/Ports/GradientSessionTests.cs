using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
// Aliased deliberately: there are two types named GradientSpec and two named GradientPlacement. The
// Ops.Paint pair is the one the renderer consumes; the Documents pair belongs to fill layers and carries
// neither an alpha track nor a dither flag.
using GradientPlacement = Darkraise.Imaging.Ops.Paint.GradientPlacement;
using GradientSpec = Darkraise.Imaging.Ops.Paint.GradientSpec;

namespace Darkraise.Imaging.Editor.Tests.Ports;

/// <summary>
/// The gradient drag as a SESSION (FR-TOOL-06): previews while it is dragged, folds into one undo entry,
/// and restores cleanly when abandoned.
///
/// <para>These live app-side rather than in the engine suite for one specific reason, recorded in the
/// spec. A session that cancels with a bare <c>Publish</c> instead of
/// <c>RestoreBaselineAndNotify</c> leaves the revision chain CORRECT and every consumer stale — so an
/// engine test reading <c>CurrentRevision</c> passes either way. Only something watching the app's own
/// projection can see it, which is what <see cref="CancellingAnnouncesToTheAppsProjection"/> does.</para>
/// </summary>
public sealed class GradientSessionTests
{
    private const int T = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<Document> WhitePageAsync(EngineRuntime engine) =>
        await engine.Documents.CreateAsync(
            new SizeI(32, 8),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    private static LayerId OnlyLayer(Document doc) => doc.CurrentRevision.Root.Children[0].Id;

    private static GradientSpec BlackToBlack =>
        new(
            [
                new ColorStop(0f, new ColorRgba(0, 0, 0, 255), 0.5f),
                new ColorStop(1f, new ColorRgba(0, 0, 0, 255), 0.5f),
            ],
            []
        );

    private static (int B, int G, int R, int A) ReadPixel(Document doc, LayerId id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        using var lease = layer.Surface.ReadTile(new TileIndex(x / T, y / T));
        int i = (((y % T) * T) + (x % T)) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static IGradientHandle Begin(Document doc, LayerId layer, float opacity) =>
        new DocumentGradientPort(doc).BeginGradient(
            layer,
            BlackToBlack,
            GradientShape.Linear,
            reverse: false,
            dither: false,
            opacity
        );

    [Fact]
    public async Task OneDragIsOneHistoryEntry()
    {
        await using var engine = NewEngine();
        var doc = await WhitePageAsync(engine);
        var layer = OnlyLayer(doc);
        int before = doc.History.Snapshot.Entries.Length;

        await using (var handle = Begin(doc, layer, 1f))
        {
            await handle.DragToAsync(new PointD(0, 0), new PointD(8, 0), Ct);
            await handle.DragToAsync(new PointD(0, 0), new PointD(16, 0), Ct);
            await handle.DragToAsync(new PointD(0, 0), new PointD(31, 0), Ct);
            Assert.True((await handle.CommitAsync(Ct)).Succeeded);
        }

        // Three previews and one commit. Every preview publishes a VOLATILE revision, which never
        // enters history — a session that let them through would need three undos to take back one drag.
        Assert.Equal(before + 1, doc.History.Snapshot.Entries.Length);
    }

    /// <summary>
    /// The trap this session's base class exists to prevent: commit republishes the pinned baseline
    /// FIRST, so the command runs against the state the gesture started from. Without that it applies on
    /// top of the last preview — which already contains the gradient — and lands it twice.
    ///
    /// <para><b>The reduced opacity is load-bearing.</b> An opaque Normal fill applied twice is
    /// idempotent, so at opacity 1 a doubled commit is indistinguishable from a correct one. At 0.5 the
    /// two differ by a whole halving.</para>
    /// </summary>
    [Fact]
    public async Task AReducedOpacityGradientIsNotAppliedTwice()
    {
        await using var engine = NewEngine();
        var doc = await WhitePageAsync(engine);
        var layer = OnlyLayer(doc);

        await using (var handle = Begin(doc, layer, 0.5f))
        {
            await handle.DragToAsync(new PointD(0, 0), new PointD(31, 0), Ct);
            await handle.DragToAsync(new PointD(0, 0), new PointD(31, 0), Ct);
            Assert.True((await handle.CommitAsync(Ct)).Succeeded);
        }

        // The control: the same command, once, with no session anywhere near it.
        await using var controlEngine = NewEngine();
        var control = await WhitePageAsync(controlEngine);
        var controlLayer = OnlyLayer(control);
        Assert.True(
            (
                await control.ExecuteAsync(
                    new GradientFillCommand(
                        controlLayer,
                        BlackToBlack,
                        new GradientPlacement
                        {
                            Shape = GradientShape.Linear,
                            Start = new PointD(0, 0),
                            End = new PointD(31, 0),
                            Units = GradientUnits.Document,
                        },
                        0.5f
                    ),
                    null,
                    Ct
                )
            ).Succeeded
        );

        Assert.Equal(ReadPixel(control, controlLayer, 16, 4), ReadPixel(doc, layer, 16, 4));
        // ...and the fixture discriminates: half-black over white is grey, not white and not black.
        Assert.InRange(ReadPixel(doc, layer, 16, 4).R, 100, 160);
    }

    /// <summary>
    /// Cancelling has to ANNOUNCE, not merely restore. <c>Document.RestoreBaselineAndNotify</c>
    /// republishes the baseline, clears the preview dirty rect, invalidates the compositor and raises
    /// <c>Changed</c>; a bare publish does only the first. The revision chain is identical either way,
    /// which is precisely why this assertion watches the app's projection —
    /// <c>DocumentLayerTreeSource</c> republishes <c>Document.Changed</c> — rather than the revision.
    /// </summary>
    [Fact]
    public async Task CancellingAnnouncesToTheAppsProjection()
    {
        await using var engine = NewEngine();
        var doc = await WhitePageAsync(engine);
        var layer = OnlyLayer(doc);
        using var projection = new DocumentLayerTreeSource(doc, post: run => run());
        int announcements = 0;
        projection.Changed += () => announcements++;

        await using (var handle = Begin(doc, layer, 1f))
        {
            await handle.DragToAsync(new PointD(0, 0), new PointD(31, 0), Ct);
            int duringDrag = announcements;
            handle.Cancel();

            Assert.True(
                announcements > duringDrag,
                "cancelling published the baseline without announcing it: the revision chain is right "
                    + "and every consumer — the canvas, the layers panel — is still showing the "
                    + "abandoned gradient"
            );
        }

        // And the picture really is back.
        Assert.Equal((255, 255, 255, 255), ReadPixel(doc, layer, 16, 4));
        Assert.Empty(doc.History.Snapshot.Entries);
    }

    [Fact]
    public async Task ADragAppearsOnTheDocumentBeforeTheCommit()
    {
        await using var engine = NewEngine();
        var doc = await WhitePageAsync(engine);
        var layer = OnlyLayer(doc);

        await using var handle = Begin(doc, layer, 1f);
        await handle.DragToAsync(new PointD(0, 0), new PointD(31, 0), Ct);

        // Mid-gesture, with nothing committed: the volatile revision already carries the gradient.
        Assert.Equal((0, 0, 0, 255), ReadPixel(doc, layer, 16, 4));
        Assert.Empty(doc.History.Snapshot.Entries);
    }
}
