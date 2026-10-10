using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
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
        var (store, revision) = TestDocs.TwoLayerRgb8(px: 800); // 800x800 composite
        var svc = new ExportService(TestEngines.Codecs, new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ExportSettings(
                FileFormat.Png,
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                new ResizeOnExport(ResizeAxis.LongEdge, 400, ResampleFilter.Lanczos3),
                MetadataPolicy.Preserve,
                ExportColorMode.ConvertToSRgb
            );
            await svc.ExportAsync(revision, path, settings, null, TestContext.Current.CancellationToken);

            var decoded = new WicDecoder(new WicFactory()).Decode(
                await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken),
                store,
                out _,
                out var delta
            );
            try
            {
                Assert.Equal(new SizeI(400, 400), decoded.Surface.Size); // resized on export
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
            revision.Release();
        }
    }

    // No backend: PNG is the engine's own encoder, at either depth.
    [Theory]
    [Portable]
    [InlineData(PixelDepthOption.Bpc8)]
    [InlineData(PixelDepthOption.Bpc16)]
    public async Task ExportAsync_Png_WithoutAnyBackend_WritesAFileTheEngineDecodes(PixelDepthOption depth)
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        var svc = new ExportService(systemCodecs: null, new ColorEngine(), text: null);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ExportSettings(
                FileFormat.Png,
                new PngOptions(depth, Alpha: true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            await svc.ExportAsync(revision, path, settings, null, ct);

            var sink = new MemoryRasterSink();
            PngDecoder.Decode(await File.ReadAllBytesAsync(path, ct), sink, ct);
            Assert.Equal(new SizeI(64, 64), sink.Size);
            Assert.Equal(depth == PixelDepthOption.Bpc16 ? TileFormat.Bgra16 : TileFormat.Bgra8, sink.Format);
            Assert.Contains(sink.Pixels, b => b != 0);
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
        var svc = new ExportService(TestEngines.Codecs, new ColorEngine(), TestEngines.Text);
        var settings = new ExportSettings(
            FileFormat.Png,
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
            var svc = new ExportService(TestEngines.Codecs, new ColorEngine(), TestEngines.Text);
            var settings = new ExportSettings(
                FileFormat.Png,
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
            var svc = new ExportService(TestEngines.Codecs, new ColorEngine(), TestEngines.Text);
            var settings = new ExportSettings(
                FileFormat.Png,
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
        var (store, revision) = SingleLayerWithProfile(64, ColorProfile.AdobeRgbCompatible.Id);
        var svc = new ExportService(TestEngines.Codecs, new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ExportSettings(
                FileFormat.Png,
                new PngOptions(PixelDepthOption.Bpc8, true),
                Resize: null,
                MetadataPolicy.Preserve,
                ExportColorMode.ConvertToSRgb
            );
            await svc.ExportAsync(revision, path, settings, null, TestContext.Current.CancellationToken);

            var decoded = new WicDecoder(new WicFactory()).Decode(
                await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken),
                store,
                out _,
                out var delta
            );
            try
            {
                Assert.Equal(new SizeI(64, 64), decoded.Surface.Size);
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
            revision.Release();
        }
    }

    [Fact]
    public async Task ExportAsync_Jpeg_ForcesEightBitDepth_FromSixteenBitSource()
    {
        var (store, revision) = SingleLayer16Bit(64);
        var svc = new ExportService(TestEngines.Codecs, new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        try
        {
            var settings = new ExportSettings(
                FileFormat.Jpeg,
                new JpegOptions(90, ChromaSubsampling.Y444),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            await svc.ExportAsync(revision, path, settings, null, TestContext.Current.CancellationToken);

            var decoded = new WicDecoder(new WicFactory()).Decode(
                await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken),
                store,
                out _,
                out var delta
            );
            try
            {
                Assert.Equal(revision.CanvasSize, decoded.Surface.Size);
                Assert.Equal(TileFormat.Bgra8, decoded.Format); // JPEG is always 8bpc regardless of source depth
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
            revision.Release();
        }
    }

    [Fact]
    public async Task ExportAsync_WebP_ThrowsCodecUnavailable()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        var svc = new ExportService(TestEngines.Codecs, new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.webp");
        try
        {
            var settings = new ExportSettings(
                FileFormat.WebP,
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
        var svc = new ExportService(TestEngines.Codecs, new ColorEngine(), TestEngines.Text);
        var settings = new ExportSettings(
            FileFormat.Png,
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

    // A single 16-bit raster layer — targeted at the depth-conversion path without pulling in
    // KitchenSink's text/shape/placed/linked layer kinds, whose composite rendering is out of scope here.
    private static (TileStore Store, DocumentRevision Revision) SingleLayer16Bit(int px)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var size = new SizeI(px, px);
        var deltas = new List<TileDeltaSet>();
        var surface = TestDocs.Paint(store, size, TileFormat.Bgra16, 0x80, deltas);
        var layer = new RasterLayer(TestDocs.Common(1, "A"), surface, new PointI(0, 0));
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var revision = DocumentRevision.CreateInitial(new RevisionId(0), size, 72.0, ColorDepth.Bpc16, ColorProfileId.SRgb, root);
        foreach (var d in deltas)
        {
            d.ReleaseAfters();
            d.Dispose();
        }
        return (store, revision);
    }
}
