using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class RectPixelCommandsTests
{
    private static readonly (int B, int G, int R, int A) Transparent = (0, 0, 0, 0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<(Document Doc, LayerId Layer)> NewDocAsync(
        EngineRuntime engine,
        int width,
        int height,
        ColorDepth depth = ColorDepth.Bpc8
    )
    {
        var doc = await engine.Documents.CreateAsync(
            new SizeI(width, height),
            72,
            depth,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );
        return (doc, doc.CurrentRevision.Root.Children[0].Id);
    }

    private static byte[] Solid(int width, int height, byte r, byte g, byte b, byte a)
    {
        var px = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            px[i * 4] = r;
            px[i * 4 + 1] = g;
            px[i * 4 + 2] = b;
            px[i * 4 + 3] = a;
        }
        return px;
    }

    private static Slice S(uint id, string name, int x, int y, int w, int h) => new(new SliceId(id), name, new RectI(x, y, w, h));

    private static int Entries(Document doc) => doc.History.Snapshot.Entries.Length;

    private static (int B, int G, int R, int A) Px(Document doc, LayerId layer, int x, int y)
    {
        var raster = (RasterLayer)doc.CurrentRevision.FindLayer(layer)!;
        using var lease = raster.Surface.ReadTile(new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize));
        int o = ((y % TileFormat.TileSize) * TileFormat.TileSize + (x % TileFormat.TileSize)) * 4;
        var p = lease.Pixels;
        return (p[o], p[o + 1], p[o + 2], p[o + 3]);
    }

    private static (int B, int G, int R, int A) Px16(Document doc, LayerId layer, int x, int y)
    {
        var raster = (RasterLayer)doc.CurrentRevision.FindLayer(layer)!;
        using var lease = raster.Surface.ReadTile(new TileIndex(0, 0));
        var p = MemoryMarshal.Cast<byte, ushort>(lease.Pixels);
        int o = (y * TileFormat.TileSize + x) * 4;
        return (p[o], p[o + 1], p[o + 2], p[o + 3]);
    }

    [Fact]
    public async Task WriteRect_StoresStraightPixelsExactly_TransparentOnesIncluded()
    {
        await using var engine = NewEngine();
        var (doc, layer) = await NewDocAsync(engine, 64, 48);

        var first = await doc.ExecuteAsync(
            new WriteRectCommand(layer, new RectI(10, 20, 4, 3), Solid(4, 3, 200, 100, 50, 128)),
            null,
            Ct
        );

        Assert.True(first.Succeeded);
        Assert.Equal((50, 100, 200, 128), Px(doc, layer, 10, 20));
        Assert.Equal((50, 100, 200, 128), Px(doc, layer, 13, 22));
        Assert.Equal(Transparent, Px(doc, layer, 14, 20));
        Assert.Equal(Transparent, Px(doc, layer, 10, 23));
        Assert.Equal(Transparent, Px(doc, layer, 9, 20));

        var second = await doc.ExecuteAsync(
            new WriteRectCommand(layer, new RectI(11, 21, 2, 2), Solid(2, 2, 9, 8, 7, 0)),
            null,
            Ct
        );

        Assert.True(second.Succeeded);
        Assert.Equal((7, 8, 9, 0), Px(doc, layer, 11, 21));
        Assert.Equal((50, 100, 200, 128), Px(doc, layer, 10, 21));
    }

    [Fact]
    public async Task WriteRect_IsOneUndoStep_AndUndoRestoresThePixels()
    {
        await using var engine = NewEngine();
        var (doc, layer) = await NewDocAsync(engine, 64, 48);
        int before = Entries(doc);

        await doc.ExecuteAsync(new WriteRectCommand(layer, new RectI(2, 2, 3, 3), Solid(3, 3, 1, 2, 3, 255)), null, Ct);

        Assert.Equal(before + 1, Entries(doc));
        Assert.Equal("Write Pixels", doc.History.Snapshot.Entries[^1].DisplayName);
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Equal(Transparent, Px(doc, layer, 2, 2));
    }

    [Fact]
    public async Task WriteRect_SpansATileBoundary()
    {
        await using var engine = NewEngine();
        var (doc, layer) = await NewDocAsync(engine, 300, 20);

        await doc.ExecuteAsync(new WriteRectCommand(layer, new RectI(250, 5, 12, 3), Solid(12, 3, 255, 0, 0, 255)), null, Ct);

        Assert.Equal((0, 0, 255, 255), Px(doc, layer, 250, 5));
        Assert.Equal((0, 0, 255, 255), Px(doc, layer, 255, 7));
        Assert.Equal((0, 0, 255, 255), Px(doc, layer, 256, 5));
        Assert.Equal((0, 0, 255, 255), Px(doc, layer, 261, 7));
        Assert.Equal(Transparent, Px(doc, layer, 262, 5));
        Assert.Equal(Transparent, Px(doc, layer, 249, 5));
    }

    [Fact]
    public async Task WriteRect_ClipsAtTheCanvasEdge()
    {
        await using var engine = NewEngine();
        var (doc, layer) = await NewDocAsync(engine, 64, 48);

        var result = await doc.ExecuteAsync(
            new WriteRectCommand(layer, new RectI(60, 10, 10, 2), Solid(10, 2, 255, 255, 255, 255)),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal((255, 255, 255, 255), Px(doc, layer, 63, 10));
        Assert.Equal((255, 255, 255, 255), Px(doc, layer, 60, 11));
        Assert.Equal(Transparent, Px(doc, layer, 59, 10));
    }

    [Fact]
    public async Task WriteRect_OnA16BitDocument_ExpandsEveryChannelBy257()
    {
        await using var engine = NewEngine();
        var (doc, layer) = await NewDocAsync(engine, 16, 16, ColorDepth.Bpc16);

        await doc.ExecuteAsync(new WriteRectCommand(layer, new RectI(3, 4, 2, 2), Solid(2, 2, 200, 100, 50, 128)), null, Ct);

        Assert.Equal((50 * 257, 100 * 257, 200 * 257, 128 * 257), Px16(doc, layer, 3, 4));
        Assert.Equal((50 * 257, 100 * 257, 200 * 257, 128 * 257), Px16(doc, layer, 4, 5));
        Assert.Equal(Transparent, Px16(doc, layer, 5, 4));
    }

    [Fact]
    public void WriteRect_WithTheWrongByteCount_IsRefusedAtConstruction()
    {
        Assert.Throws<ArgumentException>(() => new WriteRectCommand(new LayerId(1), new RectI(0, 0, 2, 2), new byte[15]));
        Assert.Throws<ArgumentException>(() => new WriteRectCommand(new LayerId(1), new RectI(0, 0, 0, 2), []));
    }

    [Fact]
    public async Task WriteRect_OnALockedOrUnknownLayer_FailsAndLeavesTheDocument()
    {
        await using var engine = NewEngine();
        var (doc, layer) = await NewDocAsync(engine, 64, 48);
        var before = doc.CurrentRevision;

        var unknown = await doc.ExecuteAsync(
            new WriteRectCommand(new LayerId(999), new RectI(0, 0, 1, 1), new byte[4]),
            null,
            Ct
        );
        Assert.False(unknown.Succeeded);
        Assert.Equal("UnknownLayer", unknown.Failure!.Code);

        await doc.ExecuteAsync(
            new SetLayerPropertiesCommand(layer, new LayerPropertyChanges(Locks: LayerLocks.Pixels)),
            null,
            Ct
        );
        var locked = doc.CurrentRevision;
        var result = await doc.ExecuteAsync(new WriteRectCommand(layer, new RectI(0, 0, 1, 1), new byte[4]), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal("LayerLockedException", result.Failure!.Code);
        Assert.Same(locked, doc.CurrentRevision);
        Assert.NotSame(before, locked);
    }

    [Fact]
    public async Task ClearRects_MakesEveryRectangleTransparent_AndLeavesTheRest_InOneEntry()
    {
        await using var engine = NewEngine();
        var (doc, layer) = await NewDocAsync(engine, 64, 48);
        await doc.ExecuteAsync(new WriteRectCommand(layer, new RectI(8, 8, 8, 8), Solid(8, 8, 1, 2, 3, 255)), null, Ct);
        int before = Entries(doc);

        var result = await doc.ExecuteAsync(
            new ClearRectsCommand(layer, new[] { new RectI(8, 8, 4, 4), new RectI(12, 12, 4, 4) }),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(Transparent, Px(doc, layer, 8, 8));
        Assert.Equal(Transparent, Px(doc, layer, 11, 11));
        Assert.Equal(Transparent, Px(doc, layer, 12, 12));
        Assert.Equal(Transparent, Px(doc, layer, 15, 15));
        Assert.Equal((3, 2, 1, 255), Px(doc, layer, 12, 8));
        Assert.Equal((3, 2, 1, 255), Px(doc, layer, 8, 12));
        Assert.Equal(before + 1, Entries(doc));
        Assert.Equal("Clear Pixels", doc.History.Snapshot.Entries[^1].DisplayName);
        await doc.History.UndoAsync(Ct);
        Assert.Equal((3, 2, 1, 255), Px(doc, layer, 8, 8));
    }

    [Fact]
    public async Task ClearRects_WithNothingToClear_PublishesNothing()
    {
        await using var engine = NewEngine();
        var (doc, layer) = await NewDocAsync(engine, 64, 48);
        var before = doc.CurrentRevision;
        int entries = Entries(doc);

        var empty = await doc.ExecuteAsync(new ClearRectsCommand(layer, Array.Empty<RectI>()), null, Ct);
        var outside = await doc.ExecuteAsync(
            new ClearRectsCommand(layer, new[] { new RectI(100, 100, 5, 5), new RectI(1, 1, 0, 3) }),
            null,
            Ct
        );

        Assert.True(empty.Succeeded);
        Assert.True(outside.Succeeded);
        Assert.Same(before, doc.CurrentRevision);
        Assert.Equal(entries, Entries(doc));
    }

    [Fact]
    public async Task ArrangeSlices_MovesPixelsAndBounds_DropsTheRest_AndFlattensToOneLayer()
    {
        await using var engine = NewEngine();
        var (doc, bg) = await NewDocAsync(engine, 64, 64);
        var s1 = S(1, "one", 0, 0, 8, 8);
        var s2 = S(2, "two", 16, 0, 8, 8);
        var s3 = S(3, "three", 24, 8, 8, 8);
        await doc.ExecuteAsync(new SetSlicesCommand(ImmutableArray.Create(s1, s2, s3)), null, Ct);
        await doc.ExecuteAsync(new WriteRectCommand(bg, s1.Bounds, Solid(8, 8, 255, 0, 0, 255)), null, Ct);
        await doc.ExecuteAsync(new WriteRectCommand(bg, s2.Bounds, Solid(8, 8, 0, 255, 0, 255)), null, Ct);
        await doc.ExecuteAsync(new WriteRectCommand(bg, s3.Bounds, Solid(8, 8, 0, 0, 255, 255)), null, Ct);
        await doc.ExecuteAsync(new WriteRectCommand(bg, new RectI(20, 12, 1, 1), Solid(1, 1, 255, 255, 0, 255)), null, Ct);
        await doc.ExecuteAsync(new AddEmptyLayerCommand("top"), null, Ct);
        var top = doc.CurrentRevision.Root.Children.Single(c => c.Id != bg).Id;
        await doc.ExecuteAsync(new WriteRectCommand(top, new RectI(1, 1, 1, 1), Solid(1, 1, 10, 20, 30, 255)), null, Ct);
        int entries = Entries(doc);

        var result = await doc.ExecuteAsync(
            new ArrangeSlicesCommand(
                new SizeI(32, 16),
                new Dictionary<SliceId, PointI> { [s1.Id] = new PointI(0, 8), [s2.Id] = new PointI(8, 0) }
            ),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal(new SizeI(32, 16), doc.CurrentRevision.CanvasSize);
        var merged = Assert.IsType<RasterLayer>(Assert.Single(doc.CurrentRevision.Root.Children));
        Assert.Equal(
            new[] { S(1, "one", 0, 8, 8, 8), S(2, "two", 8, 0, 8, 8), S(3, "three", 24, 8, 8, 8) },
            doc.CurrentRevision.Slices.ToArray()
        );
        Assert.Equal((0, 0, 255, 255), Px(doc, merged.Id, 0, 8));
        Assert.Equal((0, 0, 255, 255), Px(doc, merged.Id, 7, 15));
        Assert.Equal((30, 20, 10, 255), Px(doc, merged.Id, 1, 9));
        Assert.Equal((0, 255, 0, 255), Px(doc, merged.Id, 8, 0));
        Assert.Equal((0, 255, 0, 255), Px(doc, merged.Id, 15, 7));
        Assert.Equal((255, 0, 0, 255), Px(doc, merged.Id, 24, 8));
        Assert.Equal((255, 0, 0, 255), Px(doc, merged.Id, 31, 15));
        Assert.Equal(Transparent, Px(doc, merged.Id, 0, 0));
        Assert.Equal(Transparent, Px(doc, merged.Id, 16, 8));
        Assert.Equal(Transparent, Px(doc, merged.Id, 20, 12));
        Assert.Equal(entries + 1, Entries(doc));
        Assert.Equal("Repack", doc.History.Snapshot.Entries[^1].DisplayName);

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        Assert.Equal(new SizeI(64, 64), doc.CurrentRevision.CanvasSize);
        Assert.Equal(2, doc.CurrentRevision.Root.Children.Length);
        Assert.Equal(new[] { s1, s2, s3 }, doc.CurrentRevision.Slices.ToArray());
        Assert.Equal((0, 0, 255, 255), Px(doc, bg, 0, 0));
    }

    [Fact]
    public async Task ArrangeSlices_WithNoMoves_KeepsEverySlice_AndClearsEverythingOutsideThem()
    {
        await using var engine = NewEngine();
        var (doc, bg) = await NewDocAsync(engine, 64, 64);
        var s1 = S(1, "one", 0, 0, 8, 8);
        await doc.ExecuteAsync(new SetSlicesCommand(ImmutableArray.Create(s1)), null, Ct);
        await doc.ExecuteAsync(new WriteRectCommand(bg, s1.Bounds, Solid(8, 8, 255, 0, 0, 255)), null, Ct);
        await doc.ExecuteAsync(new WriteRectCommand(bg, new RectI(50, 50, 2, 2), Solid(2, 2, 9, 9, 9, 255)), null, Ct);

        var result = await doc.ExecuteAsync(
            new ArrangeSlicesCommand(new SizeI(64, 64), new Dictionary<SliceId, PointI>()),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        var merged = Assert.IsType<RasterLayer>(Assert.Single(doc.CurrentRevision.Root.Children));
        Assert.Equal(new[] { s1 }, doc.CurrentRevision.Slices.ToArray());
        Assert.Equal((0, 0, 255, 255), Px(doc, merged.Id, 3, 3));
        Assert.Equal(Transparent, Px(doc, merged.Id, 50, 50));
    }

    [Fact]
    public async Task ArrangeSlices_NamingAnUnknownSlice_FailsAndLeavesTheDocument()
    {
        await using var engine = NewEngine();
        var (doc, _) = await NewDocAsync(engine, 64, 64);
        await doc.ExecuteAsync(new SetSlicesCommand(ImmutableArray.Create(S(1, "one", 0, 0, 8, 8))), null, Ct);
        var before = doc.CurrentRevision;

        var result = await doc.ExecuteAsync(
            new ArrangeSlicesCommand(new SizeI(64, 64), new Dictionary<SliceId, PointI> { [new SliceId(99)] = new PointI(0, 0) }),
            null,
            Ct
        );

        Assert.False(result.Succeeded);
        Assert.Equal("UnknownLayer", result.Failure!.Code);
        Assert.Same(before, doc.CurrentRevision);
    }
}
