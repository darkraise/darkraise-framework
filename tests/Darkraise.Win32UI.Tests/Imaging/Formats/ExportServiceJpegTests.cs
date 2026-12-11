using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The JPEG half of ExportServiceTests: the export encodes with the registry's managed JPEG codec, and WIC reads
// the file back as an independent decoder. Serialized for the same historical reason as ExportServiceTests.
[Collection("VerificationHooks")]
public sealed class ExportServiceJpegTests
{
    [Fact]
    public async Task ExportAsync_Jpeg_ForcesEightBitDepth_FromSixteenBitSource()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, revision) = SingleLayer16Bit(64);
        var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        try
        {
            var settings = new ExportSettings(
                "jpeg",
                new JpegOptions(90, ChromaSubsampling.Y444),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            await svc.ExportAsync(revision, path, settings, null, ct);

            var sink = new MemoryPixelSink();
            new WicDecoder(new WicFactory()).DecodeToSink(await File.ReadAllBytesAsync(path, ct), sink, ct, out _);
            Assert.Equal(revision.CanvasSize, sink.Size);
            Assert.Equal(TileFormat.Bgra8, sink.Format); // JPEG is always 8bpc regardless of source depth
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    // A single 16-bit raster layer, targeted at the depth-conversion path without pulling in KitchenSink's
    // text/shape/placed/linked layer kinds, whose composite rendering is out of scope here.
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
