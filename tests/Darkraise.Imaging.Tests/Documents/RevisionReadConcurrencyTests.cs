using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using Xunit.Sdk;

namespace Darkraise.Imaging.Tests.Documents;

// A scrub command that COWs the target raster layer's tile (0,0) with a fixed left/right pattern and
// bumps the layer ContentVersion. Every preview is built from the session baseline, so its COW'd tile
// is a fresh buffer unique to the preview (SurfaceWriter always Rents on write) that reaches refcount 0
// when the next preview supersedes it — the reachable path that frees a revision's tiles mid-read.
file sealed class FillPatternCommand(LayerId target) : DocumentCommand
{
    public const byte LeftValue = 0x40;
    public const byte RightValue = 0xC0;

    public override string DisplayName => "FillPattern";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.FindLayer(target)!;
        using var w = ctx.OpenWriter(node.Surface);
        const int T = TileFormat.TileSize;
        var span = w.GetTileSpan(new TileIndex(0, 0));
        for (int y = 0; y < T; y++)
        for (int x = 0; x < T; x++)
        {
            byte v = x < T / 2 ? LeftValue : RightValue;
            int o = (y * T + x) * 4;
            span[o] = v;
            span[o + 1] = v;
            span[o + 2] = v;
            span[o + 3] = 0xFF;
        }
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(0, 0, T, T));
        // Distinct ContentVersion per preview so the thumbnail cache misses and actually re-reads tiles.
        var bumped = node.Common with
        {
            ContentVersion = ctx.NextContentVersion(),
        };
        var updated = ((RasterLayer)node.WithCommon(bumped)).WithSurface(s, node.Offset);
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, updated));
    }
}

file sealed class FillPatternScrubDescriptor(LayerId target) : IInteractiveDescriptor<int>
{
    public string DisplayName => "FillPatternScrub";

    public IInteractiveHandler<int> CreateHandler(DocumentRevision baseline)
    {
        if (baseline.FindLayer(target) is not RasterLayer)
            throw new InvalidLayerOperationException(
                LayerOperationError.UnknownLayer,
                $"Layer {target.Value} is not a raster layer"
            );
        return new Handler(target);
    }

    private sealed class Handler(LayerId target) : IInteractiveHandler<int>
    {
        public DocumentCommand BuildCommand(int value) => new FillPatternCommand(target);
    }
}

// Regression for the revision-lifetime defect: HistogramService and LayerThumbnailRenderer read
// Document.CurrentRevision unpinned and then lease its tiles synchronously on the caller's thread. A
// concurrent volatile-preview Publish Releases the previous revision to refcount 0 and reclaims its
// tiles mid-read. Pre-fix each read can observe InvalidOperationException("Dead tile handle."); post-fix
// (the service pins the revision for the read) every read succeeds with correct content.
public sealed class RevisionReadConcurrencyTests
{
    private const int TilePixels = 256 * 256;
    private const int HalfPixels = 128 * 256; // one half of the 256x256 tile

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Histogram_ConcurrentWithRevisionPublishing_NeverReadsFreedTile()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await MakeFilledDoc(e);
        var layerId = doc.CurrentRevision.Root.Children[0].Id;

        await RunStress(
            doc,
            layerId,
            async () =>
                VerifyHistogram(
                    await doc.ComputeHistogramAsync(
                        new HistogramRequest(HistogramScope.LayerContent, layerId, false, true),
                        Ct
                    )
                )
        );
    }

    [Fact]
    public async Task Thumbnail_ConcurrentWithRevisionPublishing_NeverReadsFreedTile()
    {
        await using var e = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await MakeFilledDoc(e);
        var layerId = doc.CurrentRevision.Root.Children[0].Id;

        await RunStress(
            doc,
            layerId,
            async () =>
                VerifyThumbnail(await doc.Thumbnails.RenderLayerThumbnailAsync(layerId, 16, Ct))
        );
    }

    private static async Task<Document> MakeFilledDoc(EngineRuntime e)
    {
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var id = doc.CurrentRevision.Root.Children[0].Id;
        // Commit the pattern once so the baseline's tile (0,0) is buffer-backed (not a uniform fast path)
        // and every scrub preview rewrites the same known content.
        await doc.ExecuteAsync(new FillPatternCommand(id), null, Ct);
        return doc;
    }

    private sealed class StressState
    {
        public bool Stop;
        public Exception? Error;
        public int Publishes;
        public int Reads;

        // Scheduling latency, recorded because the budget clock starts on the test thread BEFORE the
        // worker tasks are queued. Under thread-pool starvation a task can first run after the budget has
        // already elapsed, which produces zero publishes/reads — indistinguishable from a real engine bug
        // unless the delay is reported. See the diagnostic in the assertions below.
        public double MutatorStartMs = -1;
        public double FirstReaderStartMs = -1;
    }

    // One writer thread scrubs (publishing a volatile preview per iteration, each Release-ing the prior
    // preview to refcount 0), while several reader threads hammer the service. The read runs on the
    // reader's own thread, so its tile lease races the worker-lane reclaim.
    private static async Task RunStress(Document doc, LayerId layerId, Func<Task> readOnce)
    {
        var state = new StressState();
        var budget = TimeSpan.FromSeconds(4);
        // The stress budget is measured from the mutator's ACTUAL first execution, not from here. Measured
        // failure: `mutatorStart=4369ms` against a 4000 ms budget with `publishes=0` — the thread pool did
        // not schedule the mutator until after the budget had already elapsed, so its first loop check was
        // false and it published nothing, while the readers (started at 1 ms) logged 25,689 reads. Charging
        // queue latency to the work budget made a saturated pool look like an engine bug.
        //
        // `queued` still runs from here, for the diagnostics and for a hard ceiling so a pool that never
        // schedules the mutator fails loudly instead of hanging in Task.WhenAll.
        var queued = new Stopwatch();
        var sw = new Stopwatch();
        var hardCeiling = TimeSpan.FromSeconds(60);
        var session = doc.BeginInteractive(new FillPatternScrubDescriptor(layerId));
        try
        {
            queued.Start();
            var mutator = Task.Run(async () =>
            {
                try
                {
                    Volatile.Write(ref state.MutatorStartMs, queued.Elapsed.TotalMilliseconds);
                    sw.Start(); // budget starts now, with the work, not with the queueing
                    int i = 0;
                    while (
                        !Volatile.Read(ref state.Stop)
                        && sw.Elapsed < budget
                        && queued.Elapsed < hardCeiling
                        && Volatile.Read(ref state.Error) is null
                    )
                    {
                        await session.UpdateAsync(i++, Ct);
                        Interlocked.Increment(ref state.Publishes);
                    }
                }
                catch (Exception ex)
                {
                    Interlocked.CompareExchange(ref state.Error, ex, null);
                }
                finally
                {
                    Volatile.Write(ref state.Stop, true);
                }
            });

            var readers = new Task[3];
            for (int r = 0; r < readers.Length; r++)
                readers[r] = Task.Run(async () =>
                {
                    try
                    {
                        Interlocked.CompareExchange(
                            ref state.FirstReaderStartMs,
                            queued.Elapsed.TotalMilliseconds,
                            -1
                        );
                        while (!Volatile.Read(ref state.Stop))
                        {
                            await readOnce();
                            Interlocked.Increment(ref state.Reads);
                        }
                    }
                    catch (Exception ex)
                    {
                        Interlocked.CompareExchange(ref state.Error, ex, null);
                        Volatile.Write(ref state.Stop, true);
                    }
                });

            var all = new Task[readers.Length + 1];
            Array.Copy(readers, all, readers.Length);
            all[^1] = mutator;
            // Bounded: now that the budget starts with the mutator's first execution rather than with the
            // queueing, a mutator the pool never schedules would otherwise wait here forever instead of
            // exiting on an already-elapsed budget. A TimeoutException names that, rather than hanging.
            await Task.WhenAll(all).WaitAsync(hardCeiling, Ct);
        }
        finally
        {
            await session.DisposeAsync();
        }

        // Every assertion carries the scheduling picture. Without it an intermittent failure here cannot be
        // told apart from a real use-after-free, which is the only thing this test exists to catch.
        string diag =
            $"[budget={budget.TotalMilliseconds:F0}ms wall={queued.Elapsed.TotalMilliseconds:F0}ms "
            + $"work={sw.Elapsed.TotalMilliseconds:F0}ms "
            + $"mutatorStart={state.MutatorStartMs:F0}ms firstReaderStart={state.FirstReaderStartMs:F0}ms "
            + $"publishes={state.Publishes} reads={state.Reads}]";

        Assert.True(state.Error is null, $"a concurrent read failed {diag}: {state.Error}");
        // Anti-vacuity: both sides must have actually run, or a "pass" proves nothing. A start time at or
        // past the budget means the thread pool never scheduled the task in time — starvation, not a bug.
        Assert.True(state.Publishes > 0, $"the mutator never published a preview {diag}");
        Assert.True(state.Reads > 0, $"no reader ever completed a read {diag}");
    }

    // Full 256x256 tile: left half (x < 128) is LeftValue, right half is RightValue, all opaque. Grayscale
    // luma equals the channel value, so each of R/G/B/Luma splits 32768 / 32768 across the two bins. A
    // reclaimed or ABA-swapped buffer breaks these exact counts; a truncated read breaks the total.
    private static void VerifyHistogram(HistogramData h)
    {
        if (
            h.PixelCount != TilePixels
            || h.Red.Span[FillPatternCommand.LeftValue] != HalfPixels
            || h.Red.Span[FillPatternCommand.RightValue] != HalfPixels
            || h.Green.Span[FillPatternCommand.LeftValue] != HalfPixels
            || h.Green.Span[FillPatternCommand.RightValue] != HalfPixels
            || h.Blue.Span[FillPatternCommand.LeftValue] != HalfPixels
            || h.Blue.Span[FillPatternCommand.RightValue] != HalfPixels
            || h.Luma.Span[FillPatternCommand.LeftValue] != HalfPixels
            || h.Luma.Span[FillPatternCommand.RightValue] != HalfPixels
        )
            throw new XunitException(
                $"histogram content mismatch: count={h.PixelCount} "
                    + $"R[lo]={h.Red.Span[FillPatternCommand.LeftValue]} "
                    + $"R[hi]={h.Red.Span[FillPatternCommand.RightValue]}"
            );
    }

    // 256x256 -> 16x16 downsample: left 8 columns average LeftValue, right 8 columns RightValue, alpha
    // fully opaque. A wrong-length or freed buffer breaks the shape; ABA-swapped pixels break the values.
    private static void VerifyThumbnail(ThumbnailBitmap t)
    {
        if (!t.HasContent || t.Width != 16 || t.Height != 16 || t.Bgra.Length != 16 * 16 * 4)
            throw new XunitException(
                $"thumbnail shape mismatch: content={t.HasContent} w={t.Width} h={t.Height} len={t.Bgra.Length}"
            );
        var px = t.Bgra.Span;
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
        {
            int o = (y * 16 + x) * 4;
            int expected = x < 8 ? FillPatternCommand.LeftValue : FillPatternCommand.RightValue;
            for (int c = 0; c < 3; c++)
                if (Math.Abs(px[o + c] - expected) > 2)
                    throw new XunitException(
                        $"thumbnail pixel mismatch at ({x},{y}) ch{c}: got {px[o + c]} expected ~{expected}"
                    );
            if (px[o + 3] != 255)
                throw new XunitException($"thumbnail alpha mismatch at ({x},{y}): got {px[o + 3]}");
        }
    }
}
