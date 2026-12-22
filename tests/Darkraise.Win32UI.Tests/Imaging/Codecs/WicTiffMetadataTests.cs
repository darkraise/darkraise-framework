using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Imaging.Codecs;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

// A TIFF decoded by WicTiffCodec opens with the metadata module's blocks, not WIC's (spec §7, A35). The portable
// codec takes TIFF by default, so this engine's registry has none.
public sealed class WicTiffMetadataTests
{
    private const string File = "cases/tiff-full.tif";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Open_tiff_through_wic()
    {
        switch (MetadataCorpus.Load().Availability(File))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }

        byte[] bytes = System.IO.File.ReadAllBytes(MetadataCorpus.Path(File));
        ImageMetadata blocks;
        using (IByteSource source = ByteSource.FromMemory(bytes))
        {
            blocks = MetadataReader.Read(source, cancellationToken: Ct).ToBlocks();
        }
        Assert.NotNull(blocks.Exif);
        Assert.NotNull(blocks.Xmp);
        Assert.NotNull(blocks.IccProfile);

        string path = Path.Combine(Path.GetTempPath(), $"darkraise-wic-tiff-metadata-{Guid.NewGuid():N}.tif");
        await System.IO.File.WriteAllBytesAsync(path, bytes, Ct);
        await using var engine = EngineRuntime.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = TiffWindowsRegistryTests.WithoutPortableTiff(),
            }.UseWindowsImaging()
        );
        try
        {
            Assert.IsType<WicTiffCodec>(engine.Codecs.Find("tiff", CodecCapabilities.Decode));
            ImageInfo codec;
            using (IByteSource source = ByteSource.FromMemory(bytes))
            {
                Assert.Equal("tiff", engine.Codecs.Detect(source, ".tif")?.Id);
                codec = engine.Codecs.Identify(source, extensionHint: ".tif", cancellationToken: Ct);
            }

            var opened = await engine.Documents.OpenAsync(path, ct: Ct);

            DocumentMetadata metadata = opened.Document.CurrentRevision.Metadata;
            Assert.Equal(blocks.Exif, metadata.ExifBlock.ToArray());
            Assert.Equal(blocks.Xmp, metadata.XmpBlock.ToArray());
            Assert.Equal(blocks.Iptc ?? [], metadata.IptcBlock.ToArray());
            // The document's profile comes from the decoder's ICC, which must be the profile the module reads.
            Assert.Equal(blocks.IccProfile, codec.IccProfile);
            Assert.DoesNotContain(opened.Warnings, w => w.Kind == ImportWarningKind.MetadataUnreadable);
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }
}
