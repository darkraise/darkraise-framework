using System.Collections.Immutable;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class ClipboardCodecAccessTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Clipboard_IsPubliclyReachable_AndCachedPerRuntime()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );

        var first = engine.Clipboard;
        var second = engine.Clipboard;

        Assert.NotNull(first);
        Assert.Same(first, second); // one codec per runtime, like WicDecoder
    }

    [Fact]
    public async Task DecodeResult_Dispose_ReleasesSurfaceOnce()
    {
        // The decoded surface's tiles each carry their initial writer reference. Disposing the result
        // performs the single release the ownership contract requires; disposing again must not
        // over-release, or the pool's accounting goes negative and the buffers are handed out twice.
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        long baseline = store.Pool.ResidentBytes;

        byte[] dib = DibV5.Encode(SyntheticImage.BgraWithAlpha(8, 8), new SizeI(8, 8));
        var codec = new ClipboardCodec(new WicFactory(), store, TestEngines.Text);
        var result = await codec.DecodeAsync(new ClipboardPixels(ClipboardFormat.DibV5, dib, ImmutableArray<string>.Empty), Ct);

        Assert.NotNull(result.Surface);
        Assert.True(store.Pool.ResidentBytes > baseline);

        result.Dispose();
        long afterFirst = store.Pool.ResidentBytes;
        result.Dispose(); // idempotent

        Assert.Equal(baseline, afterFirst);
        Assert.Equal(afterFirst, store.Pool.ResidentBytes);
    }
}
