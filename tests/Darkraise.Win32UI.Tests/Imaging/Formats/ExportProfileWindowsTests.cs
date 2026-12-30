using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The Windows half of ExportProfileTests: WicTiffCodec, which a host adds itself now that the portable codec writes
// TIFF, carries no ICC profile.
[Collection("VerificationHooks")]
public sealed class ExportProfileWindowsTests
{
    [Fact]
    public async Task Tiff_through_wic_warns_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var size = new SizeI(8, 8);
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfile.DisplayP3.Id,
            GroupLayer.NewRoot(size)
        );
        CodecRegistry registry = TiffWindowsRegistryTests.WithoutPortableTiff();
        var service = new ExportService(registry, new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-export-profile-{Guid.NewGuid():N}.tif");
        try
        {
            var settings = new ExportSettings(
                "tiff",
                new TiffOptions(TiffCompression.Lzw, PixelDepthOption.Bpc8),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            ExportResult result = await service.ExportAsync(revision, path, settings, null, ct);

            OperationWarning warning = Assert.Single(result.Warnings);
            Assert.Equal("export.metadata-not-carried", warning.Code);
            Assert.Contains("ICC profile", warning.Message, StringComparison.Ordinal);
            using IByteSource written = ByteSource.FromFile(path);
            ImageInfo info = registry.Identify(written, cancellationToken: ct);
            Assert.Equal((size.Width, size.Height), (info.Width, info.Height));
            Assert.Null(info.IccProfile);
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }
}
