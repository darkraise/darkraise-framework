using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Recovery;

// Fills a whole tile with a single byte, mirroring the helper of the same name in RecoveryDisabledTests.
file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// RecoveryManager.WriteSnapshotAsync/OpenSnapshotAsync: a document's state in a folder the host owns, with the
// manager's own recovery switched off.
public sealed class HostSnapshotTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine(string root) =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = root, Enabled = false },
            }
        );

    private static byte FirstByte(Document doc, TileIndex tile)
    {
        var surface = ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface;
        using var lease = surface.ReadTile(tile);
        return lease.Pixels[0];
    }

    [Fact]
    public async Task Write_Again_KeepsOneManifest_AndOnlyTheTileFilesTheHeadNeeds()
    {
        string root = Directory.CreateTempSubdirectory("darkraise-imaging-host-").FullName;
        string folder = Path.Combine(root, "copy");
        await using (var a = NewEngine(Path.Combine(root, "engine")))
        {
            var doc = await a.Documents.CreateAsync(
                new SizeI(512, 512),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            for (byte n = 1; n <= 5; n++)
            {
                await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), n), ct: Ct);
                Assert.True(await a.Recovery.WriteSnapshotAsync(doc.Id, folder, Ct));
            }

            Assert.Single(Directory.GetFiles(folder, "manifest-g*.json"));
            Assert.Single(Directory.GetFiles(folder, "tiles-g*.bin")); // one tile was painted, again and again
        }

        // A later process goes on with the same folder: its first write must not take a number the head still uses.
        await using var b = NewEngine(Path.Combine(root, "engine"));
        var opened = await b.Recovery.OpenSnapshotAsync(folder, Ct);
        Assert.True(opened.History.IsDirty);
        Assert.Equal(5, FirstByte(opened, new TileIndex(0, 0)));
        string before = File.ReadAllText(Path.Combine(folder, "current.json"));
        await opened.ExecuteAsync(new FillTileCommand(new TileIndex(1, 1), 9), ct: Ct);
        Assert.True(await b.Recovery.WriteSnapshotAsync(opened.Id, folder, Ct));
        Assert.NotEqual(before, File.ReadAllText(Path.Combine(folder, "current.json")));
        var again = await b.Recovery.OpenSnapshotAsync(folder, Ct);
        Assert.Equal(5, FirstByte(again, new TileIndex(0, 0)));
        Assert.Equal(9, FirstByte(again, new TileIndex(1, 1)));
    }

    [Fact]
    public async Task Write_OfAClosedDocument_WritesNothing()
    {
        string root = Directory.CreateTempSubdirectory("darkraise-imaging-host-").FullName;
        string folder = Path.Combine(root, "copy");
        await using var e = NewEngine(Path.Combine(root, "engine"));
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await e.Documents.CloseAsync(doc.Id);
        Assert.False(await e.Recovery.WriteSnapshotAsync(doc.Id, folder, Ct));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task Open_OfATileFileOverTwoGigabytes_ReadsItsTiles()
    {
        string root = Directory.CreateTempSubdirectory("darkraise-imaging-host-").FullName;
        string folder = Path.Combine(root, "copy");
        try
        {
            await using var e = NewEngine(Path.Combine(root, "engine"));
            var doc = await e.Documents.CreateAsync(
                new SizeI(256, 256),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 7), ct: Ct);
            Assert.True(await e.Recovery.WriteSnapshotAsync(doc.Id, folder, Ct));
            using (var tiles = new FileStream(Path.Combine(folder, "tiles-g0000.bin"), FileMode.Open))
                tiles.SetLength((1L << 31) + 1);

            var opened = await e.Recovery.OpenSnapshotAsync(folder, Ct);

            Assert.Equal(7, FirstByte(opened, new TileIndex(0, 0)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
