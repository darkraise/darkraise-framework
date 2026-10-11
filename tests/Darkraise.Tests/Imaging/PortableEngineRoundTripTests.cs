using System.IO.Compression;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tiles;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests;

// Fills a whole tile with a single byte and marks its canvas-space dirty rect, like the helper of the same
// name in Recovery/RelaunchTests.cs.
file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        ctx.EnsureUnlocked(node, LayerMutationKind.Pixels);
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// What an engine with no backend at all must still do on every OS: save a .dfp with its PNG preview and open
// it again, and snapshot a dirty document for recovery and recover it in the next session. Saves join the
// VerificationHooks collection like every other class that saves.
[Portable]
[Collection("VerificationHooks")]
public sealed class PortableEngineRoundTripTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineOptions Options(string? recoveryDirectory = null) =>
        new()
        {
            WorkerThreads = 1,
            Gpu = GpuMode.Off,
            Recovery = recoveryDirectory is null
                ? new RecoveryOptions()
                : new RecoveryOptions { RecoveryDirectory = recoveryDirectory },
        };

    private static async Task<Document> NewPaintedDocumentAsync(EngineRuntime engine)
    {
        var document = await engine.Documents.CreateAsync(
            new SizeI(300, 200),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await document.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x55), ct: Ct);
        return document;
    }

    private static MemoryRasterSink DecodePng(ReadOnlyMemory<byte> png)
    {
        var sink = new MemoryRasterSink();
        PngDecoder.Decode(png, sink, Ct);
        return sink;
    }

    private static byte[] FirstTile(Document document)
    {
        var layer = Assert.IsType<RasterLayer>(document.CurrentRevision.Root.Children[0]);
        using var lease = layer.Surface.ReadTile(new TileIndex(0, 0));
        return lease.Pixels.ToArray();
    }

    [Fact]
    public async Task ASavedDfp_HoldsADecodablePreview_AndOpensAgain()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-portable-{Guid.NewGuid():N}.dfp");
        await using var engine = EngineRuntime.Create(Options());
        try
        {
            var document = await NewPaintedDocumentAsync(engine);
            byte[] painted = FirstTile(document);

            await engine.Documents.SaveAsync(document, path, ct: Ct);

            using (var zip = ZipFile.OpenRead(path))
            {
                using var entry = zip.GetEntry("preview.png")!.Open();
                using var png = new MemoryStream();
                await entry.CopyToAsync(png, Ct);
                var preview = DecodePng(png.ToArray());
                Assert.Equal(new SizeI(300, 200), preview.Size);
                Assert.Equal(new byte[] { 0x55, 0x55, 0x55, 0x55 }, preview.Pixel8At(10, 10));
                Assert.Equal(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, preview.Pixel8At(280, 10));
            }

            var reopened = (await engine.Documents.OpenDfpAsync(path, ct: Ct)).Document;
            Assert.Equal(new SizeI(300, 200), reopened.CurrentRevision.CanvasSize);
            Assert.Equal(painted, FirstTile(reopened));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ASnapshot_IsFoundWithItsPreview_AndRecovered_ByTheNextSession()
    {
        string recovery = Directory.CreateTempSubdirectory("darkraise-imaging-portable-").FullName;
        try
        {
            byte[] painted;
            await using (var first = EngineRuntime.Create(Options(recovery)))
            {
                var document = await NewPaintedDocumentAsync(first);
                painted = FirstTile(document);
                await first.Recovery.SnapshotNowAsync(document.Id, Ct);
            }

            await using var second = EngineRuntime.Create(Options(recovery));
            var candidate = Assert.Single(await second.Recovery.ScanAsync(Ct));
            Assert.True(candidate.IsReadable);
            var preview = DecodePng(candidate.PreviewPng);
            Assert.Equal(new SizeI(300, 200), preview.Size);
            Assert.Equal(new byte[] { 0x55, 0x55, 0x55, 0x55 }, preview.Pixel8At(10, 10));

            var recovered = await second.Recovery.RecoverAsync(candidate.Id, ct: Ct);
            Assert.Equal(new SizeI(300, 200), recovered.CurrentRevision.CanvasSize);
            Assert.True(recovered.History.IsDirty);
            Assert.Equal(painted, FirstTile(recovered));
        }
        finally
        {
            Directory.Delete(recovery, recursive: true);
        }
    }
}
