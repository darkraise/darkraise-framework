using Darkraise.Imaging.Editor;
using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

// Doc 02 §Layer masks: an adjustment layer's "built-in" mask is created eagerly, not lazily on first
// paint. Exercised against a real Document/engine rather than a fake, because the point being proven
// is that AddAdjustmentLayerCommand.Apply itself constructs the mask — a fake ILayerEditPort (as
// AdjustmentCoordinatorTests uses) only records the command object and never calls Apply.
public sealed class AddAdjustmentLayerCommandTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ANewAdjustmentLayer_HasARevealAllMask()
    {
        await using var engine = NewEngine();
        var doc = await SingleLayerDocAsync(engine);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive); // precondition: nothing selected
        var command = new AddAdjustmentLayerCommand(
            "Invert",
            AdjustmentKind.Invert,
            new InvertParameters(),
            LayerInsertion.AboveTop
        );

        var result = await doc.ExecuteAsync(command, ct: Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        var mask = doc.CurrentRevision.FindLayer(command.CreatedId)!.Mask;
        Assert.NotNull(mask);
        Assert.Equal(255, mask.DefaultValue);
        Assert.True(mask.Enabled);
        Assert.True(mask.LinkedToLayer);
    }

    [Fact]
    public async Task WithAnActiveSelection_TheBuiltInMaskMatchesIt()
    {
        await using var engine = NewEngine();
        var doc = await SingleLayerDocAsync(engine);
        await doc.ExecuteAsync(
            new SetSelectionShapeCommand(
                new RectangleShape(new RectD(0, 0, 32, 32)),
                SelectionCombineMode.Replace
            ),
            ct: Ct
        );
        var command = new AddAdjustmentLayerCommand(
            "Invert",
            AdjustmentKind.Invert,
            new InvertParameters(),
            LayerInsertion.AboveTop
        );

        var result = await doc.ExecuteAsync(command, ct: Ct);

        Assert.True(result.Succeeded, result.Failure?.Message);
        var mask = doc.CurrentRevision.FindLayer(command.CreatedId)!.Mask;
        Assert.NotNull(mask);
        Assert.Equal(0, mask.DefaultValue);
        Assert.Equal(255, MaskValueAt(mask, 10, 10)); // inside the selection: revealed
        Assert.Equal(0, MaskValueAt(mask, 50, 50)); // outside: hidden
    }

    private static byte MaskValueAt(LayerMask mask, int x, int y)
    {
        const int tileSize = TileFormat.TileSize;
        using var lease = mask.Surface.Surface.ReadTile(new TileIndex(x / tileSize, y / tileSize));
        int idx = ((y % tileSize) * tileSize + (x % tileSize)) * TileFormat.Alpha8.BytesPerPixel;
        return lease.Pixels[idx];
    }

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
}
