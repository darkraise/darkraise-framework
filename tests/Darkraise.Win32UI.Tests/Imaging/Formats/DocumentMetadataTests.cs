using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Doc 10's bake-and-report contract has two halves. The bake half is covered by
// WicEncodeTests.Bake_AllOrientations_ProducesUprightPixels. This pins the report half: the original
// tag must reach the opened document, because pixels alone cannot say what was applied to them.
public sealed class DocumentMetadataTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine(global::Darkraise.Imaging.Codecs.CodecRegistry? codecs = null) =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = codecs,
            }
        );

    private static Guid ContainerTiff() => new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3");

    private static async Task<string> WriteOrientedTiffAsync(int orientation)
    {
        byte[] pixels = SyntheticImage.Bgra8(4, 6, seed: 11);
        byte[] tiff = new WicEncoder(new WicFactory()).EncodeWithOrientation(
            pixels,
            new SizeI(4, 6),
            TileFormat.Bgra8,
            ContainerTiff(),
            orientation
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.tif");
        await File.WriteAllBytesAsync(path, tiff, Ct);
        return path;
    }

    [Fact]
    public void EmptyMetadata_ReportsAnUprightOrientation()
    {
        Assert.Equal(1, DocumentMetadata.Empty.ExifOrientation);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(8)]
    public async Task OpenAsync_RecordsTheBakedOrientation_OnTheRevisionMetadata(int orientation)
    {
        await using var engine = NewEngine();
        string path = await WriteOrientedTiffAsync(orientation);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(orientation, result.Document.CurrentRevision.Metadata.ExifOrientation);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_OfATransposedSource_RecordsTheTagWhilePixelsAreAlreadyUpright()
    {
        // Orientation 6 swaps the axes: a 4x6 source decodes to a 6x4 canvas. The canvas proves the
        // bake happened; the metadata proves the tag survived it. Asserting only one of the two would
        // let a build that baked but forgot to report — or reported but forgot to bake — pass.
        await using var engine = NewEngine();
        string path = await WriteOrientedTiffAsync(6);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(new SizeI(6, 4), result.Document.CurrentRevision.CanvasSize);
            Assert.Equal(6, result.Document.CurrentRevision.Metadata.ExifOrientation);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_OfAWebP_ReportsUpright_BecauseTheFormatCarriesNoOrientationTag()
    {
        await using var engine = NewEngine(
            TestEngines
                .Registry.ToBuilder()
                .Add(new FixtureWebPCodec(), global::Darkraise.Imaging.Codecs.CodecPriority.Default + 1)
                .Build()
        );
        var size = new SizeI(16, 16);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.webp");
        await File.WriteAllBytesAsync(path, FixtureWebP.Encode(SyntheticImage.Gradient(size.Width, size.Height), size), Ct);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(1, result.Document.CurrentRevision.Metadata.ExifOrientation);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
