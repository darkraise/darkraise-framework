using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

// FR-SEL-08 through the two ports the app uses, over a real engine document.
public sealed class QuickMaskPortTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e) =>
        e.Documents.CreateAsync(
            new SizeI(32, 32),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    [Fact]
    public async Task EnterAndExit_TurnTheModeOnAndOff()
    {
        await using var engine = NewEngine();
        var doc = await NewDoc(engine);
        var port = new DocumentSelectionPort(doc);
        Assert.False(port.IsQuickMask);

        Assert.Null((await port.EnterQuickMaskAsync(Red, 0.4f)).RefusalReason);
        Assert.True(port.IsQuickMask);
        Assert.Equal(0.4f, doc.CurrentRevision.Selection.QuickMask!.OverlayOpacity);
        Assert.Equal(Red, doc.CurrentRevision.Selection.QuickMask.OverlayColor);

        Assert.Null((await port.ExitQuickMaskAsync()).RefusalReason);
        Assert.False(port.IsQuickMask);
    }

    [Fact]
    public async Task ACommandsOwnRefusal_ComesBackAsARefusal()
    {
        await using var engine = NewEngine();
        var port = new DocumentSelectionPort(await NewDoc(engine));

        var result = await port.ExitQuickMaskAsync();

        Assert.Equal("Quick Mask is not on.", result.RefusalReason);
    }

    [Fact]
    public async Task AQuickMaskStrokeOutsideQuickMask_IsRefusedNotThrown()
    {
        await using var engine = NewEngine();
        var paint = new DocumentPaintPort(await NewDoc(engine));

        var start = paint.BeginStroke(
            new StrokeSpec
            {
                Tool = BrushToolKind.Brush,
                Brush = new BrushParameters
                {
                    DiameterPx = 10,
                    Hardness = 1,
                    Opacity = 1,
                    Flow = 1,
                },
                TargetLayer = null,
                Target = PaintTargetKind.SelectionMask,
            }
        );

        Assert.Equal("Quick Mask is not on.", start.RefusalReason);
    }
}
