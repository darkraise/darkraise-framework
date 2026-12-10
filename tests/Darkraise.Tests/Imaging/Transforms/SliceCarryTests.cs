using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

// Whole-canvas geometry carries the document's slices with it, in the same history entry as the pixels. Every case
// runs on a 300 x 200 canvas with a small slice (10, 20, 40, 30) and a slice covering the whole canvas.
public sealed class SliceCarryTests : IAsyncDisposable
{
    private readonly List<EngineRuntime> _engines = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        foreach (var engine in _engines)
            await engine.DisposeAsync();
    }

    private static Slice S(uint id, string name, int x, int y, int w, int h) => new(new SliceId(id), name, new RectI(x, y, w, h));

    private async Task<Document> Open(params Slice[] slices)
    {
        var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        _engines.Add(engine);
        var doc = await engine.Documents.CreateAsync(
            new SizeI(300, 200),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        Assert.True((await doc.ExecuteAsync(new SetSlicesCommand(slices.ToImmutableArray()), null, Ct)).Succeeded);
        return doc;
    }

    private static int Entries(Document doc) => doc.History.Snapshot.Entries.Length;

    private static RectI[] Rects(Document doc) => doc.CurrentRevision.Slices.Select(s => s.Bounds).ToArray();

    private static uint[] Ids(Document doc) => doc.CurrentRevision.Slices.Select(s => s.Id.Value).ToArray();

    private static async Task<CommandResult> RunAsOneEntry(Document doc, DocumentCommand command)
    {
        int before = Entries(doc);
        var result = await doc.ExecuteAsync(command, null, Ct);
        Assert.True(result.Succeeded);
        Assert.Equal(before + 1, Entries(doc));
        return result;
    }

    [Theory]
    [InlineData("cw90", 150, 10, 30, 40, 0, 0, 200, 300, 200, 300)]
    [InlineData("ccw90", 20, 250, 30, 40, 0, 0, 200, 300, 200, 300)]
    [InlineData("half", 250, 150, 40, 30, 0, 0, 300, 200, 300, 200)]
    [InlineData("flipH", 250, 20, 40, 30, 0, 0, 300, 200, 300, 200)]
    [InlineData("flipV", 10, 150, 40, 30, 0, 0, 300, 200, 300, 200)]
    public async Task RotationsAndFlips_MapEverySlice_KeepIdsNamesAndOrder_InOneEntry(
        string op,
        int hx,
        int hy,
        int hw,
        int hh,
        int wx,
        int wy,
        int ww,
        int wh,
        int canvasW,
        int canvasH
    )
    {
        var hat = S(1, "hat.tex", 10, 20, 40, 30);
        var whole = S(2, "whole.tex", 0, 0, 300, 200);
        var doc = await Open(hat, whole);
        DocumentCommand command = op switch
        {
            "cw90" => new RotateCanvasCommand(RotationKind.Cw90),
            "ccw90" => new RotateCanvasCommand(RotationKind.Ccw90),
            "half" => new RotateCanvasCommand(RotationKind.Half),
            "flipH" => new FlipCanvasCommand(FlipAxis.Horizontal),
            _ => new FlipCanvasCommand(FlipAxis.Vertical),
        };

        await RunAsOneEntry(doc, command);

        Assert.Equal(new[] { new RectI(hx, hy, hw, hh), new RectI(wx, wy, ww, wh) }, Rects(doc));
        Assert.Equal(new uint[] { 1, 2 }, Ids(doc));
        Assert.Equal(new[] { "hat.tex", "whole.tex" }, doc.CurrentRevision.Slices.Select(s => s.Name).ToArray());
        Assert.Equal(new SizeI(canvasW, canvasH), doc.CurrentRevision.CanvasSize);

        await doc.History.UndoAsync(Ct);
        Assert.Equal(new[] { hat, whole }, doc.CurrentRevision.Slices.ToArray());
        Assert.Equal(new SizeI(300, 200), doc.CurrentRevision.CanvasSize);
    }

    [Fact]
    public async Task ImageSize_ScalesBounds_InOneEntry()
    {
        var doc = await Open(S(1, "hat.tex", 10, 20, 40, 30), S(2, "whole.tex", 0, 0, 300, 200));

        await RunAsOneEntry(doc, new ResizeImageCommand(new SizeI(600, 400), ResampleFilter.Bilinear));

        Assert.Equal(new[] { new RectI(20, 40, 80, 60), new RectI(0, 0, 600, 400) }, Rects(doc));
        await doc.History.UndoAsync(Ct);
        Assert.Equal(new[] { new RectI(10, 20, 40, 30), new RectI(0, 0, 300, 200) }, Rects(doc));
    }

    [Fact]
    public async Task ImageSize_RoundsEdgesToWholePixels_AndRemovesASliceThatRoundsAway()
    {
        var doc = await Open(S(1, "hat.tex", 10, 20, 40, 30), S(2, "speck.tex", 1, 1, 1, 1), S(3, "whole.tex", 0, 0, 300, 200));

        await RunAsOneEntry(doc, new ResizeImageCommand(new SizeI(150, 100), ResampleFilter.Bilinear));

        // The speck spans 0.5 to 1.0 on both axes: both edges round to 1, so nothing is left of it.
        Assert.Equal(new[] { new RectI(5, 10, 20, 15), new RectI(0, 0, 150, 100) }, Rects(doc));
        Assert.Equal(new uint[] { 1, 3 }, Ids(doc));
        await doc.History.UndoAsync(Ct);
        Assert.Equal(new uint[] { 1, 2, 3 }, Ids(doc));
    }

    [Theory]
    [InlineData(CanvasAnchor.TopLeft, 400, 300, 10, 20)]
    [InlineData(CanvasAnchor.Center, 400, 300, 60, 70)]
    [InlineData(CanvasAnchor.BottomRight, 400, 300, 110, 120)]
    public async Task CanvasSize_OffsetsSlicesByTheAnchor_InOneEntry(
        CanvasAnchor anchor,
        int width,
        int height,
        int expectedX,
        int expectedY
    )
    {
        var doc = await Open(S(1, "hat.tex", 10, 20, 40, 30));

        await RunAsOneEntry(doc, new ResizeCanvasCommand(new SizeI(width, height), anchor, null));

        Assert.Equal(new[] { new RectI(expectedX, expectedY, 40, 30) }, Rects(doc));
        await doc.History.UndoAsync(Ct);
        Assert.Equal(new[] { new RectI(10, 20, 40, 30) }, Rects(doc));
    }

    [Fact]
    public async Task CanvasSize_ShrinkingKeepsSlicesThatEndUpOutsideTheCanvas()
    {
        var doc = await Open(S(1, "hat.tex", 10, 20, 40, 30), S(2, "whole.tex", 0, 0, 300, 200));

        await RunAsOneEntry(doc, new ResizeCanvasCommand(new SizeI(100, 100), CanvasAnchor.Center, null));

        Assert.Equal(new[] { new RectI(-90, -30, 40, 30), new RectI(-100, -50, 300, 200) }, Rects(doc));
    }

    [Fact]
    public async Task Crop_OffsetsClipsAndRemovesWhatIsClippedAway_InOneEntry()
    {
        var doc = await Open(
            S(1, "inside.tex", 30, 20, 40, 30),
            S(2, "edge.tex", 100, 60, 50, 50),
            S(3, "outside.tex", 200, 150, 20, 20)
        );

        await RunAsOneEntry(doc, new CropCommand(new RectD(20, 10, 100, 80), 0, false, ResampleFilter.Bicubic));

        Assert.Equal(new SizeI(100, 80), doc.CurrentRevision.CanvasSize);
        Assert.Equal(new[] { new RectI(10, 10, 40, 30), new RectI(80, 50, 20, 30) }, Rects(doc));
        Assert.Equal(new uint[] { 1, 2 }, Ids(doc));
        await doc.History.UndoAsync(Ct);
        Assert.Equal(new uint[] { 1, 2, 3 }, Ids(doc));
        Assert.Equal(new RectI(100, 60, 50, 50), doc.CurrentRevision.Slices[1].Bounds);
    }

    [Fact]
    public async Task RevealAll_AfterANonDestructiveCrop_ShiftsTheSlicesBack()
    {
        var doc = await Open(S(1, "inside.tex", 30, 20, 40, 30));
        await doc.ExecuteAsync(new CropCommand(new RectD(20, 10, 100, 80), 0, false, ResampleFilter.Bicubic), null, Ct);
        Assert.Equal(new[] { new RectI(10, 10, 40, 30) }, Rects(doc));

        await RunAsOneEntry(doc, new RevealAllCommand());

        Assert.Equal(new SizeI(300, 200), doc.CurrentRevision.CanvasSize);
        Assert.Equal(new[] { new RectI(30, 20, 40, 30) }, Rects(doc));
    }

    [Fact]
    public async Task CropWithAStraightenAngle_RemovesTheSlicesWithAWarning()
    {
        var doc = await Open(S(1, "hat.tex", 30, 20, 40, 30));

        var result = await RunAsOneEntry(doc, new CropCommand(new RectD(20, 10, 100, 80), 5, false, ResampleFilter.Bicubic));

        Assert.Empty(doc.CurrentRevision.Slices);
        Assert.Contains(result.Warnings, w => w.Code == "SlicesDroppedOnRotate");
        await doc.History.UndoAsync(Ct);
        Assert.Single(doc.CurrentRevision.Slices);
    }

    [Fact]
    public async Task AnArbitraryRotation_RemovesTheSlicesWithAWarning()
    {
        var doc = await Open(S(1, "hat.tex", 10, 20, 40, 30));

        var result = await RunAsOneEntry(doc, new RotateCanvasCommand(RotationKind.Arbitrary, 30));

        Assert.Empty(doc.CurrentRevision.Slices);
        Assert.Contains(result.Warnings, w => w.Code == "SlicesDroppedOnRotate");
        await doc.History.UndoAsync(Ct);
        Assert.Equal(new[] { new RectI(10, 20, 40, 30) }, Rects(doc));
    }
}
