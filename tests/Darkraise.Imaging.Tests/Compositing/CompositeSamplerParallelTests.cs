using System.Diagnostics;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

// Paints the base layer with a pattern that varies WITHIN every tile as well as between tiles. Uniform
// content would let a race over shared per-tile scratch write identical bytes from every thread — real,
// and invisible to any number of repetitions. Every pixel is fully opaque so the export test's PNG
// round-trip is exactly lossless rather than premultiplication-dependent.
file sealed class FillVaryingCommand : DocumentCommand
{
    public override string DisplayName => "FillVarying";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        var (tilesX, tilesY) = TileMath.TileCount(ctx.Revision.CanvasSize);
        using var w = ctx.OpenWriter(node.Surface);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var span = w.GetTileSpan(new TileIndex(tx, ty));
            for (int i = 0; i + 3 < span.Length; i += 4)
            {
                span[i] = (byte)((i * 5) + (tx * 37));
                span[i + 1] = (byte)((i * 3) + (ty * 53));
                span[i + 2] = (byte)((i * 11) + (tx * 17) + (ty * 29));
                span[i + 3] = 0xFF;
            }
        }
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkWholeCanvas();
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset))
        );
    }
}

// Marks the canvas dirty without changing a pixel, so the next read genuinely recomposites instead of
// being served whole from the composite cache.
file sealed class TouchCommand : DocumentCommand
{
    public override string DisplayName => "Touch";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        ctx.MarkWholeCanvas();
        return ctx.With();
    }
}

// Serialized alongside the other export tests for the reason ExportPresetStoreTests spells out.
[Collection("VerificationHooks")]
public sealed class CompositeSamplerParallelTests
{
    private const int CanvasPx = 1024; // 4x4 = 16 level-0 tiles, above the parallel threshold

    // THE ROUND COUNT IS LOAD-BEARING AND MUST NOT BE TRIMMED. A race shows up only on the interleavings
    // that happen to expose it, and the narrower the window the more repetition it takes to hit one.
    // Measured against a blit whose LAST ROW ALONE detours through one buffer shared by the workers —
    // about a kilobyte of window against a tile's milliseconds of compositing: one round caught it in 6
    // of 12 runs, 40 rounds in 11 of 12, and this count in 12 of 12. A wide race (the whole tile through
    // shared scratch, which is what the belowNode branch above would be if it were fanned out) is caught
    // 12 of 12 even at one round, so the count is set by the narrow case. It costs about three seconds.
    private const int Rounds = 120;

    private static async Task<Document> NewVaryingDocAsync(EngineRuntime e, int px = CanvasPx)
    {
        var doc = await e.Documents.CreateAsync(
            new SizeI(px, px),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
        var filled = await doc.ExecuteAsync(
            new FillVaryingCommand(),
            ct: TestContext.Current.CancellationToken
        );
        Assert.True(filled.Succeeded);
        return doc;
    }

    // The serial baseline. Every read below covers exactly ONE tile, which is under the parallel
    // threshold and so takes the serial branch by construction — asserted rather than assumed. It runs
    // on a private store, the same construction ExportService.FlattenComposite uses, so its composite
    // cache is independent: a baseline built from the document's own cache would inherit any corruption
    // the parallel read had left there and agree with it.
    private static byte[] SerialBaseline(DocumentRevision revision, int px = CanvasPx)
    {
        const int S = TileFormat.TileSize;
        int bpp = revision.Format.BytesPerPixel;
        int stride = px * bpp;
        var expected = new byte[stride * px];
        using var compositor = new Compositor(
            new LayerTreeCompositeProvider(),
            TileStore.CreateForTests(Darkraise.Imaging.Memory.MemoryManager.MinimumBudgetBytes)
        );
        var sampler = new CompositeSampler(compositor);
        var (tilesX, tilesY) = TileMath.TileCount(new SizeI(px, px));
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var tileRect = new RectI(tx * S, ty * S, S, S);
            Assert.Single(TileMath.TilesCovering(tileRect)); // one tile: the serial branch
            using var lease = sampler.ReadCompositeRegion(
                revision,
                sampler.TakeStamp(),
                tileRect,
                ct: TestContext.Current.CancellationToken
            );
            for (int y = 0; y < S; y++)
                lease
                    .Pixels.Slice(y * lease.Stride, S * bpp)
                    .CopyTo(expected.AsSpan(((ty * S) + y) * stride + (tx * S * bpp), S * bpp));
        }
        return expected;
    }

    // The goldens and build/verify-tolerances.ps1 both assume a composite is a pure function of its
    // revision, so the tile loop may never let scheduling order reach the pixels. This is the only test
    // that samples THIS loop for a data race rather than a systematic tearing bug, and a race shows up
    // only on the interleavings that happen to expose it — see Rounds for why the count must not be
    // trimmed.
    [Fact]
    public async Task ReadCompositeRegion_WholeCanvas_MatchesTheSerialPerTileBaseline()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewVaryingDocAsync(e);
        var canvas = new RectI(0, 0, CanvasPx, CanvasPx);
        Assert.True(TileMath.TilesCovering(canvas).Length >= 2); // the parallel branch, not the serial one
        var expected = SerialBaseline(doc.CurrentRevision);

        for (int round = 0; round < Rounds; round++)
        {
            // Without this the composite cache answers every round after the first and the loop samples
            // the blit alone: the tile composites would run exactly once, on one interleaving, however
            // many rounds are requested.
            var touched = await doc.ExecuteAsync(
                new TouchCommand(),
                ct: TestContext.Current.CancellationToken
            );
            Assert.True(touched.Succeeded);
            using var lease = doc.Composite.ReadCompositeRegion(
                doc.CurrentRevision,
                doc.Composite.TakeStamp(),
                canvas,
                ct: TestContext.Current.CancellationToken
            );
            Assert.True(
                lease.Pixels.SequenceEqual(expected),
                $"round {round}: the parallel read differs from the serial baseline"
            );
        }
    }

    // The exported FILE, not the in-memory read: ExportService.FlattenComposite is the caller that made
    // this loop worth parallelising, and a shared-state defect there is a corrupted saved image. Resize
    // is off and the source profile is already sRGB, so nothing between the composite and the encoder
    // touches a pixel and the decoded file must equal the serial baseline byte for byte.
    [Fact]
    public async Task ExportAsync_Png_MatchesTheSerialCompositeBaseline()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewVaryingDocAsync(e);
        var expected = SerialBaseline(doc.CurrentRevision);
        var svc = new ExportService(new WicEncoder(new WicFactory()), new ColorEngine());
        string path = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.png");
        try
        {
            await svc.ExportAsync(
                doc.CurrentRevision,
                path,
                new ExportSettings(
                    FileFormat.Png,
                    new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                    Resize: null,
                    MetadataPolicy.Preserve,
                    ExportColorMode.KeepWorkingProfile
                ),
                null,
                TestContext.Current.CancellationToken
            );

            var store = TileStore.CreateForTests(
                Darkraise.Imaging.Memory.MemoryManager.MinimumBudgetBytes
            );
            var decoded = new WicDecoder(new WicFactory()).Decode(
                await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken),
                store,
                out _,
                out var delta
            );
            try
            {
                const int S = TileFormat.TileSize;
                int bpp = doc.CurrentRevision.Format.BytesPerPixel;
                int stride = CanvasPx * bpp;
                Assert.Equal(new SizeI(CanvasPx, CanvasPx), decoded.Surface.Size);
                Assert.Equal(doc.CurrentRevision.Format, decoded.Format);
                var (tilesX, tilesY) = TileMath.TileCount(decoded.Surface.Size);
                for (int ty = 0; ty < tilesY; ty++)
                for (int tx = 0; tx < tilesX; tx++)
                {
                    using var tile = decoded.Surface.ReadTile(new TileIndex(tx, ty));
                    for (int y = 0; y < S; y++)
                        Assert.True(
                            tile.Pixels.Slice(y * S * bpp, S * bpp)
                                .SequenceEqual(
                                    expected.AsSpan(
                                        ((ty * S) + y) * stride + (tx * S * bpp),
                                        S * bpp
                                    )
                                ),
                            $"tile ({tx},{ty}) row {y} of the exported file differs from the serial baseline"
                        );
                }
            }
            finally
            {
                delta.ReleaseAfters();
                delta.Dispose();
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    // A cancelled read must arrive as the OperationCanceledException its callers filter on. The dialog
    // that drives export catches it behind a `when (ct.IsCancellationRequested)` clause, and an
    // AggregateException wrapping the body's OCE slips straight past that clause — a user pressing
    // Cancel would surface as an unhandled export failure. The filter below is that exact shape.
    [Fact]
    public async Task ReadCompositeRegion_CancelledMidRead_ReachesTheCallersCancellationFilter()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await NewVaryingDocAsync(e, px: 2048); // 8x8 = 64 tiles, room to cancel mid-loop
        var canvas = new RectI(0, 0, 2048, 2048);

        bool filterMatched = false;
        for (int attempt = 0; attempt < 20 && !filterMatched; attempt++)
        {
            var touched = await doc.ExecuteAsync(
                new TouchCommand(),
                ct: TestContext.Current.CancellationToken
            );
            Assert.True(touched.Succeeded);
            using var cts = new CancellationTokenSource();
            var ct = cts.Token;
            long before = e.Diagnostics.TilesRecomposited;
            // Cancel once the read is demonstrably under way, so the cancellation is observed by the
            // loop BODY rather than by the pre-flight check a pre-cancelled token would trip.
            var canceller = Task.Run(
                () =>
                {
                    var sw = Stopwatch.StartNew();
                    while (
                        e.Diagnostics.TilesRecomposited == before && sw.Elapsed < HangGuard.Timeout
                    )
                        Thread.SpinWait(20);
                    cts.Cancel();
                },
                TestContext.Current.CancellationToken
            );
            try
            {
                using var lease = doc.Composite.ReadCompositeRegion(
                    doc.CurrentRevision,
                    doc.Composite.TakeStamp(),
                    canvas,
                    ct: ct
                );
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                filterMatched = true;
            }
            await canceller;
        }
        Assert.True(filterMatched, "no attempt was cancelled mid-read, so nothing was proven");
    }
}
