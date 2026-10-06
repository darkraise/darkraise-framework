using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public class PaintPortTests
{
    private static readonly LayerId Background = new(1);
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> SingleLayerDocAsync(EngineRuntime engine) =>
        engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    private static BrushParameters MaskBrush() =>
        new()
        {
            DiameterPx = 40,
            Hardness = 1,
            Opacity = 1f,
            Flow = 1f,
        };

    // Reads the layer's own surface rather than the composite, so a stroke that (wrongly) reached the
    // pixels instead of the mask would show up here even though the composite alpha test above cannot
    // tell the difference (both a masked-white and an untouched-white pixel composite the same).
    private static (byte B, byte G, byte R, byte A) LayerPixelAt(
        Document doc,
        LayerId layerId,
        int x,
        int y
    )
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(layerId)!;
        int lx = x - layer.Offset.X,
            ly = y - layer.Offset.Y;
        using var lease = layer.Surface.ReadTile(new TileIndex(lx >> 8, ly >> 8));
        int idx = (((ly & 255) << 8) | (lx & 255)) * 4;
        var p = lease.Pixels;
        return (p[idx], p[idx + 1], p[idx + 2], p[idx + 3]);
    }

    [Fact]
    public async Task AStrokeTargetingTheMask_PaintsTheMaskNotThePixels()
    {
        await using var engine = NewEngine();
        var doc = await SingleLayerDocAsync(engine);
        Assert.True(
            (
                await doc.ExecuteAsync(
                    new AddLayerMaskCommand(Background, new MaskInitialContent.RevealAll()),
                    ct: Ct
                )
            ).Succeeded
        );
        var port = new DocumentPaintPort(doc);
        var pixelBefore = LayerPixelAt(doc, Background, 20, 20);

        var start = port.BeginStroke(
            new StrokeSpec
            {
                Tool = BrushToolKind.Brush,
                Brush = MaskBrush(),
                TargetLayer = Background,
                Target = PaintTargetKind.LayerMask,
                Foreground = Black,
                Background = White,
            }
        );

        Assert.Null(start.RefusalReason);
        start.Handle!.Extend(new PointD(20, 20));
        await start.Handle.CommitAsync(Ct);

        // Masked away where painted: the composite the port itself reports goes transparent there.
        Assert.Equal(0, port.SampleColor(new PointD(20, 20))!.Value.A);
        // The layer's own pixels are untouched — proving the stroke reached the mask, not the pixels.
        Assert.Equal(pixelBefore, LayerPixelAt(doc, Background, 20, 20));
    }

    [Fact]
    public async Task AMaskStrokeOnALayerWithNoMask_IsRefusedNotThrown()
    {
        // No AddLayerMaskCommand here, so Background has no mask. The engine throws
        // InvalidLayerOperationException; DocumentPaintPort's existing catch list already turns
        // that into a refusal the status bar can show — no new catch clause needed.
        await using var engine = NewEngine();
        var doc = await SingleLayerDocAsync(engine);
        var port = new DocumentPaintPort(doc);

        var start = port.BeginStroke(
            new StrokeSpec
            {
                Tool = BrushToolKind.Brush,
                Brush = MaskBrush(),
                TargetLayer = Background,
                Target = PaintTargetKind.LayerMask,
                Foreground = Black,
                Background = White,
            }
        );

        Assert.NotNull(start.RefusalReason);
        Assert.Null(start.Handle);
    }

    [Fact]
    public void TheDefaultTarget_IsLayerPixels()
    {
        var spec = new StrokeSpec
        {
            Tool = BrushToolKind.Brush,
            Brush = MaskBrush(),
            TargetLayer = Background,
        };

        Assert.Equal(PaintTargetKind.LayerPixels, spec.Target);
    }

    [Fact]
    public void AStartedStrokeCarriesAHandleAndNoReason()
    {
        var start = StrokeStart.Started(new FakeStrokeHandle());

        Assert.NotNull(start.Handle);
        Assert.Null(start.RefusalReason);
    }

    [Fact]
    public void ARefusedStrokeCarriesAReasonAndNoHandle()
    {
        var start = StrokeStart.Refused("The selected layer is a group.");

        Assert.Null(start.Handle);
        Assert.Equal("The selected layer is a group.", start.RefusalReason);
    }

    [Fact]
    public void ARefusalWithoutAReasonIsRejected()
    {
        Assert.Throws<ArgumentException>(() => StrokeStart.Refused("  "));
    }

    [Fact]
    public void AStartedStrokeRejectsANullHandle()
    {
        Assert.Throws<ArgumentNullException>(() => StrokeStart.Started(null!));
    }

    private sealed class FakeStrokeHandle : IStrokeHandle
    {
        public void Extend(PointD documentPoint) { }

        public Task CommitAsync(CancellationToken ct = default) => Task.CompletedTask;

        public void Cancel() { }

        public void Dispose() { }
    }
}
