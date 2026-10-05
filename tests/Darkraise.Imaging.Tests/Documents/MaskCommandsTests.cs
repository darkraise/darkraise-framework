using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class MaskCommandsTests
{
    private static async Task<(Document, LayerId)> Doc(CancellationToken ct, int size = 64)
    {
        var e = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await e.Documents.CreateAsync(
            new SizeI(size, size),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );
        return (doc, doc.CurrentRevision.Root.Children[0].Id);
    }

    private static byte MaskValueAt(LayerMask mask, int x, int y)
    {
        const int tileSize = TileFormat.TileSize;
        using var lease = mask.Surface.Surface.ReadTile(new TileIndex(x / tileSize, y / tileSize));
        int idx = ((y % tileSize) * tileSize + (x % tileSize)) * TileFormat.Alpha8.BytesPerPixel;
        return lease.Pixels[idx];
    }

    [Fact]
    public async Task AddRevealAll_Then_ToggleDisable_Then_Delete()
    {
        var ct = TestContext.Current.CancellationToken;
        var (doc, id) = await Doc(ct);
        await doc.ExecuteAsync(
            new AddLayerMaskCommand(id, new MaskInitialContent.RevealAll()),
            null,
            ct
        );
        Assert.NotNull(doc.CurrentRevision.FindLayer(id)!.Mask);
        Assert.Equal(255, doc.CurrentRevision.FindLayer(id)!.Mask!.DefaultValue);

        await doc.ExecuteAsync(
            new SetLayerMaskStateCommand(id, Enabled: false, Linked: null),
            null,
            ct
        );
        Assert.False(doc.CurrentRevision.FindLayer(id)!.Mask!.Enabled);

        await doc.ExecuteAsync(new DeleteLayerMaskCommand(id), null, ct);
        Assert.Null(doc.CurrentRevision.FindLayer(id)!.Mask);
    }

    [Fact]
    public async Task AddMask_WhenPresent_Rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var (doc, id) = await Doc(ct);
        await doc.ExecuteAsync(
            new AddLayerMaskCommand(id, new MaskInitialContent.HideAll()),
            null,
            ct
        );
        var r = await doc.ExecuteAsync(
            new AddLayerMaskCommand(id, new MaskInitialContent.RevealAll()),
            null,
            ct
        );
        Assert.Equal(nameof(LayerOperationError.MaskStateInvalid), r.Failure!.Code);
    }

    [Fact]
    public async Task ApplyLayerMask_BakesCoverageIntoRasterAlpha()
    {
        var ct = TestContext.Current.CancellationToken;
        var (doc, id) = await Doc(ct);
        var canvasSize = doc.CurrentRevision.CanvasSize;
        await doc.ExecuteAsync(
            new AddLayerMaskCommand(
                id,
                new MaskInitialContent.FromSurface(MaskSurface.CreateUniform(canvasSize, 128))
            ),
            null,
            ct
        );

        var result = await doc.ExecuteAsync(new ApplyLayerMaskCommand(id), null, ct);

        Assert.True(result.Succeeded);
        var layer = doc.CurrentRevision.FindLayer(id)!;
        Assert.Null(layer.Mask);
        var raster = Assert.IsType<RasterLayer>(layer);
        using var lease = raster.Surface.ReadTile(new TileIndex(0, 0));
        Assert.Equal(255, lease.Pixels[0]); // B
        Assert.Equal(255, lease.Pixels[1]); // G
        Assert.Equal(255, lease.Pixels[2]); // R
        Assert.Equal(128, lease.Pixels[3]); // A = 255 * 128 / 255
    }

    [Fact]
    public async Task FromSelection_BuildsAMaskMatchingTheSelection()
    {
        var ct = TestContext.Current.CancellationToken;
        var (doc, id) = await Doc(ct, size: 256);
        await doc.ExecuteAsync(
            new SetSelectionShapeCommand(
                new RectangleShape(new RectD(0, 0, 64, 64)),
                SelectionCombineMode.Replace
            ),
            null,
            ct
        );

        await doc.ExecuteAsync(
            new AddLayerMaskCommand(id, new MaskInitialContent.FromSelection()),
            null,
            ct
        );

        var mask = doc.CurrentRevision.FindLayer(id)!.Mask;
        Assert.NotNull(mask);
        Assert.Equal(255, MaskValueAt(mask!, 10, 10)); // inside the selection: revealed
        Assert.Equal(0, MaskValueAt(mask!, 200, 200)); // outside: hidden
    }

    [Fact]
    public async Task FromSelection_WithNoActiveSelection_IsRefused()
    {
        var ct = TestContext.Current.CancellationToken;
        var (doc, id) = await Doc(ct);
        var result = await doc.ExecuteAsync(
            new AddLayerMaskCommand(id, new MaskInitialContent.FromSelection()),
            null,
            ct
        );
        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerOperationError.MaskStateInvalid), result.Failure!.Code);
    }
}
