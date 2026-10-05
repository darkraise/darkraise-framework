using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

// v0.34 D99: every command that changes the canvas size remaps the Quick Mask as it remaps Stored. The
// common case is the one the early-return guards used to miss: nothing selected, only the Quick Mask set.
public sealed class QuickMaskGeometryTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<Document> DocInQuickMask(
        EngineRuntime e,
        SizeI size,
        RectD? selected = null
    )
    {
        var doc = await e.Documents.CreateAsync(
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        if (selected is { } rect)
            await Run(
                doc,
                new SetSelectionShapeCommand(new RectangleShape(rect), SelectionCombineMode.Replace)
            );
        await Run(doc, new EnterQuickMaskCommand(Red, 0.5f));
        return doc;
    }

    private static async Task Run(Document doc, DocumentCommand command)
    {
        var result = await doc.ExecuteAsync(command, null, Ct);
        Assert.True(result.Succeeded, result.Failure?.Message);
    }

    private static MaskSurface QuickMask(Document doc) =>
        doc.CurrentRevision.Selection.QuickMask!.Mask;

    private static byte MaskAt(Document doc, int x, int y)
    {
        var surface = QuickMask(doc).Surface;
        var tile = new TileIndex(x >> 8, y >> 8);
        if (surface.TryGetUniform(tile, out var value))
            return (byte)value;
        using var lease = surface.ReadTile(tile);
        return lease.Pixels[((y & 255) << 8) | (x & 255)];
    }

    [Fact]
    public async Task ACrop_ResizesTheQuickMask()
    {
        await using var e = NewEngine();
        var doc = await DocInQuickMask(e, new SizeI(64, 64));

        await Run(doc, new CropCommand(new RectD(0, 0, 32, 32), 0, true, ResampleFilter.Bilinear));

        Assert.Equal(new SizeI(32, 32), QuickMask(doc).Size);
    }

    [Fact]
    public async Task ACrop_MovesAPaintedQuickMaskWithTheCanvas()
    {
        await using var e = NewEngine();
        var doc = await DocInQuickMask(e, new SizeI(64, 64), new RectD(8, 8, 16, 16));

        await Run(doc, new CropCommand(new RectD(8, 8, 32, 32), 0, true, ResampleFilter.Bilinear));

        Assert.Equal(255, MaskAt(doc, 2, 2));
        Assert.Equal(0, MaskAt(doc, 20, 20));
    }

    [Fact]
    public async Task AStraightenedCrop_KeepsTheQuickMaskTheCanvasSize()
    {
        await using var e = NewEngine();
        var doc = await DocInQuickMask(e, new SizeI(64, 64));

        await Run(doc, new CropCommand(new RectD(8, 8, 48, 48), 5, true, ResampleFilter.Bilinear));

        Assert.Equal(doc.CurrentRevision.CanvasSize, QuickMask(doc).Size);
    }

    [Fact]
    public async Task AnImageResize_ResizesTheQuickMask()
    {
        await using var e = NewEngine();
        var doc = await DocInQuickMask(e, new SizeI(64, 64));

        await Run(doc, new ResizeImageCommand(new SizeI(32, 48), ResampleFilter.Bilinear));

        Assert.Equal(new SizeI(32, 48), QuickMask(doc).Size);
    }

    [Fact]
    public async Task AnImageResize_ScalesAPaintedQuickMask()
    {
        await using var e = NewEngine();
        var doc = await DocInQuickMask(e, new SizeI(64, 64), new RectD(0, 0, 32, 64));

        await Run(doc, new ResizeImageCommand(new SizeI(32, 32), ResampleFilter.Bilinear));

        Assert.Equal(255, MaskAt(doc, 4, 16));
        Assert.Equal(0, MaskAt(doc, 28, 16));
    }

    // Not Quick Mask's own: Select All makes a store-less uniform mask, Deselect keeps it as Stored, and
    // Canvas Size used to read its partly covered tiles through ReadTile, which needs a store.
    [Fact]
    public async Task ACanvasResize_CopesWithAStorelessStoredSelection()
    {
        await using var e = NewEngine();
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await Run(doc, new SelectAllCommand());
        await Run(doc, new DeselectCommand());

        await Run(doc, new ResizeCanvasCommand(new SizeI(96, 64), CanvasAnchor.TopLeft, null));

        Assert.Equal(new SizeI(96, 64), doc.CurrentRevision.Selection.Stored!.Size);
    }

    [Fact]
    public async Task ACanvasResize_ResizesTheQuickMaskAndLeavesNewAreaUnselected()
    {
        await using var e = NewEngine();
        var doc = await DocInQuickMask(e, new SizeI(64, 64));

        await Run(doc, new ResizeCanvasCommand(new SizeI(96, 64), CanvasAnchor.TopLeft, null));

        Assert.Equal(new SizeI(96, 64), QuickMask(doc).Size);
        Assert.Equal(255, MaskAt(doc, 10, 10));
        Assert.Equal(0, MaskAt(doc, 80, 10));
    }

    [Fact]
    public async Task ARotate90_TurnsTheQuickMask()
    {
        await using var e = NewEngine();
        var doc = await DocInQuickMask(e, new SizeI(64, 32));

        await Run(doc, new RotateCanvasCommand(RotationKind.Cw90));

        Assert.Equal(new SizeI(32, 64), QuickMask(doc).Size);
    }

    [Fact]
    public async Task AnArbitraryRotate_KeepsTheQuickMaskTheCanvasSize()
    {
        await using var e = NewEngine();
        var doc = await DocInQuickMask(e, new SizeI(64, 64));

        await Run(doc, new RotateCanvasCommand(RotationKind.Arbitrary, 10));

        var canvas = doc.CurrentRevision.CanvasSize;
        Assert.Equal(canvas, QuickMask(doc).Size);
        Assert.Equal(255, MaskAt(doc, canvas.Width / 2, canvas.Height / 2));
        Assert.Equal(0, MaskAt(doc, 0, 0));
    }

    [Fact]
    public async Task AFlip_MirrorsAPaintedQuickMask()
    {
        await using var e = NewEngine();
        var doc = await DocInQuickMask(e, new SizeI(64, 64), new RectD(0, 0, 16, 64));

        await Run(doc, new FlipCanvasCommand(FlipAxis.Horizontal));

        Assert.Equal(255, MaskAt(doc, 60, 10));
        Assert.Equal(0, MaskAt(doc, 2, 10));
    }
}
