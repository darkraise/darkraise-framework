using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Serialized for the same historical reason as ExportPresetStoreTests, which carries the full explanation.
// Export now writes on its own "export.*" channel, so it can no longer consume an injection armed for the
// document save. This class injects no fault of its own; the attribute is kept as belt and braces.
[Collection("VerificationHooks")]
public sealed class ExportServiceTests
{
    [Fact]
    public async Task ExportAsync_Png_WritesDecodableFile_AtResizedDimensions()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 800); // 800x800 composite
        var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ExportSettings(
                "png",
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                new ResizeOnExport(ResizeAxis.LongEdge, 400, ResampleFilter.Lanczos3),
                MetadataPolicy.Preserve,
                ExportColorMode.ConvertToSRgb
            );
            await svc.ExportAsync(revision, path, settings, null, TestContext.Current.CancellationToken);

            var sink = new MemoryPixelSink();
            TestPng.Decode(
                await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken),
                sink,
                TestContext.Current.CancellationToken
            );
            Assert.Equal(new SizeI(400, 400), sink.Size); // resized on export
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    // No backend: PNG is the engine's own encoder, at either depth.
    [Theory]
    [InlineData(PixelDepthOption.Bpc8)]
    [InlineData(PixelDepthOption.Bpc16)]
    public async Task ExportAsync_Png_WithoutAnyBackend_WritesAFileTheEngineDecodes(PixelDepthOption depth)
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        var svc = new ExportService(
            global::Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault(),
            new ColorEngine(),
            text: null
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ExportSettings(
                "png",
                new PngOptions(depth, Alpha: true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            await svc.ExportAsync(revision, path, settings, null, ct);

            var sink = new MemoryPixelSink();
            TestPng.Decode(await File.ReadAllBytesAsync(path, ct), sink, ct);
            Assert.Equal(new SizeI(64, 64), sink.Size);
            Assert.Equal(depth == PixelDepthOption.Bpc16 ? TileFormat.Bgra16 : TileFormat.Bgra8, sink.Format);
            // The whole 64 px document lies inside layer B's one painted tile, so every pixel is the same.
            int bpp = sink.Format.BytesPerPixel;
            byte[] first = sink.Pixels[..bpp];
            for (int i = 0; i < sink.Pixels.Length; i += bpp)
                Assert.True(sink.Pixels.AsSpan(i, bpp).SequenceEqual(first), $"pixel {i / bpp} differs from pixel 0");
            if (depth == PixelDepthOption.Bpc16)
                Assert.Equal((ushort)0x7F7F, sink.Pixel16At(0, 0)[3]);
            else
                Assert.Equal(0x7F, sink.Pixel8At(0, 0)[3]);
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    [Fact]
    public async Task EstimateSize_MatchesActualExactly_ForPng()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 256);
        var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
        var settings = new ExportSettings(
            "png",
            new PngOptions(PixelDepthOption.Bpc8, true),
            Resize: null,
            MetadataPolicy.StripAll,
            ExportColorMode.ConvertToSRgb
        );
        long estimate = await svc.EstimateSizeAsync(revision, settings, TestContext.Current.CancellationToken);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            await svc.ExportAsync(revision, path, settings, null, TestContext.Current.CancellationToken);
            Assert.Equal(new FileInfo(path).Length, estimate); // exact counting-stream design
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    [Fact]
    public async Task EstimateSizeAsync_ConcurrentIdenticalCalls_Coalesce()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 128);
        try
        {
            var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
            var settings = new ExportSettings(
                "png",
                new PngOptions(PixelDepthOption.Bpc8, true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            var ct = TestContext.Current.CancellationToken;
            Task<long> first = svc.EstimateSizeAsync(revision, settings, ct);
            Task<long> second = svc.EstimateSizeAsync(revision, settings, ct);

            Assert.Same(first, second); // same (revisionId, settingsHash): one encode serves both callers
            Assert.Equal(await first, await second);
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task EstimateSizeAsync_DistinctRevisionsSameSettings_DoNotAlias()
    {
        // TestDocs.TwoLayerRgb8 hardcodes RevisionId(0) for every document's initial revision — the exact
        // per-document-scoped id collision the cache key must not be keyed on. Two different canvas sizes
        // guarantee two different encoded byte lengths, so a served-from-the-wrong-revision cache hit is
        // observable.
        var (_, revisionA) = TestDocs.TwoLayerRgb8(px: 64);
        var (_, revisionB) = TestDocs.TwoLayerRgb8(px: 128);
        try
        {
            Assert.Equal(revisionA.Id, revisionB.Id); // sanity: confirms the aliasing scenario is real
            var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
            var settings = new ExportSettings(
                "png",
                new PngOptions(PixelDepthOption.Bpc8, true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            var ct = TestContext.Current.CancellationToken;

            long sizeA = await svc.EstimateSizeAsync(revisionA, settings, ct);
            long sizeB = await svc.EstimateSizeAsync(revisionB, settings, ct);

            Assert.NotEqual(sizeA, sizeB); // revisionB must not be served revisionA's cached estimate
        }
        finally
        {
            revisionA.Release();
            revisionB.Release();
        }
    }

    [Fact]
    public async Task ExportAsync_ConvertsNonSRgbProfile_WithoutThrowing()
    {
        var (_, revision) = SingleLayerWithProfile(64, ColorProfile.AdobeRgbCompatible.Id);
        var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ExportSettings(
                "png",
                new PngOptions(PixelDepthOption.Bpc8, true),
                Resize: null,
                MetadataPolicy.Preserve,
                ExportColorMode.ConvertToSRgb
            );
            await svc.ExportAsync(revision, path, settings, null, TestContext.Current.CancellationToken);

            var sink = new MemoryPixelSink();
            TestPng.Decode(
                await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken),
                sink,
                TestContext.Current.CancellationToken
            );
            Assert.Equal(new SizeI(64, 64), sink.Size);
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    [Fact]
    public async Task ExportAsync_WebP_ThrowsCodecUnavailable()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        // The default registry encodes WebP, so this one holds every built-in codec but WebP's.
        var builder = new global::Darkraise.Imaging.Codecs.CodecRegistryBuilder();
        foreach (var codec in global::Darkraise.Imaging.Codecs.CodecRegistry.CreateDefault().Codecs)
        {
            if (codec.Format.Id != "webp")
                builder.Add(codec);
        }
        var svc = new ExportService(builder.Build(), new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.webp");
        try
        {
            var settings = new ExportSettings(
                "webp",
                new WebPOptions(Lossless: false, Quality: 80),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            await Assert.ThrowsAsync<CodecUnavailableException>(() =>
                svc.ExportAsync(revision, path, settings, null, TestContext.Current.CancellationToken)
            );
            Assert.False(File.Exists(path));
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task ExportBatchAsync_ThrowsNotSupported_UntilStage9()
    {
        var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
        var settings = new ExportSettings(
            "png",
            new PngOptions(PixelDepthOption.Bpc8, true),
            Resize: null,
            MetadataPolicy.StripAll,
            ExportColorMode.KeepWorkingProfile
        );
        var request = new BatchRequest(ImmutableArray.Create("a.jpg"), Path.GetTempPath(), "{name}", settings);
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            svc.ExportBatchAsync(request, null, TestContext.Current.CancellationToken)
        );
    }

    // A single-layer document at a chosen color profile — TestDocs.TwoLayerRgb8 hardcodes sRGB, so this
    // mirrors its construction with the profile parametrized to exercise the ConvertToSRgb color path.
    private static (TileStore Store, DocumentRevision Revision) SingleLayerWithProfile(int px, ColorProfileId profile)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(px, px);
        var deltas = new List<TileDeltaSet>();
        var surface = TestDocs.Paint(store, size, TileFormat.Bgra8, 0x80, deltas);
        var layer = new RasterLayer(TestDocs.Common(1, "A"), surface, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), size, 72.0, ColorDepth.Bpc8, profile, root);
        foreach (var d in deltas)
        {
            d.ReleaseAfters();
            d.Dispose();
        }
        return (store, revision);
    }

    private static readonly ExportSettings PngSettings = new(
        "png",
        new PngOptions(PixelDepthOption.Bpc8, true),
        Resize: null,
        MetadataPolicy.StripAll,
        ExportColorMode.KeepWorkingProfile
    );

    [Fact]
    public async Task EstimateSizeAsync_ACallerThatCancels_CancelsOnlyItself()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        try
        {
            var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
            using var first = new CancellationTokenSource();
            using var third = new CancellationTokenSource();
            Task<long> cancelledFirst = svc.EstimateSizeAsync(revision, PngSettings, first.Token);
            Task<long> stays = svc.EstimateSizeAsync(revision, PngSettings, CancellationToken.None);
            Task<long> cancelledThird = svc.EstimateSizeAsync(revision, PngSettings, third.Token);
            first.Cancel();
            third.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledFirst);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledThird);
            Assert.True(await stays > 0);
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task EstimateSizeAsync_AfterEveryCallerCancelled_StartsAgain()
    {
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
        using (var only = new CancellationTokenSource())
        {
            Task<long> cancelled = svc.EstimateSizeAsync(revision, PngSettings, only.Token);
            // CancelAsync waits for a thread of the pool, and the estimate could end before it gets one.
            only.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        }

        Assert.True(await svc.EstimateSizeAsync(revision, PngSettings, TestContext.Current.CancellationToken) > 0);
        revision.Release();
        Assert.True(
            SpinWait.SpinUntil(() => store.Pool.ResidentBytes == 0, TimeSpan.FromSeconds(30)),
            "the cancelled estimate still holds the revision"
        );
    }

    [Theory]
    [InlineData(ResizeAxis.LongEdge, 0)]
    [InlineData(ResizeAxis.Width, -5)]
    [InlineData(ResizeAxis.Percent, double.NaN)]
    [InlineData(ResizeAxis.Height, double.PositiveInfinity)]
    public async Task ExportAsync_WithASizeThatIsNone_IsRefused(ResizeAxis axis, double value)
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 40);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
            var settings = PngSettings with { Resize = new ResizeOnExport(axis, value, ResampleFilter.Bilinear) };

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                svc.ExportAsync(revision, path, settings, null, TestContext.Current.CancellationToken)
            );
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                svc.EstimateSizeAsync(revision, settings, TestContext.Current.CancellationToken)
            );

            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    [Theory]
    [InlineData(ResizeAxis.LongEdge, 25_000)]
    [InlineData(ResizeAxis.LongEdge, 40_000)]
    [InlineData(ResizeAxis.Percent, 1e300)]
    public async Task ExportAsync_OverTheDocumentLimits_IsRefused(ResizeAxis axis, double value)
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 40);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
            var settings = PngSettings with { Resize = new ResizeOnExport(axis, value, ResampleFilter.Nearest) };

            await Assert.ThrowsAsync<DocumentLimitException>(() =>
                svc.ExportAsync(revision, path, settings, null, TestContext.Current.CancellationToken)
            );
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }
}
