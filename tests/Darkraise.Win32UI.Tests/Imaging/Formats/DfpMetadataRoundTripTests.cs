using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tiles;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The .dfp metadata entries (doc 10: metadata/exif.bin and metadata/xmp.xml). The owner's decision was
// that these hold the REAL blocks rather than our own carrier, so another tool can read them — which is
// why the test opens the container and inspects the entry itself, not just the round-tripped document.
// Joins the VerificationHooks collection not because it arms faults but because it SAVES: VerificationHooks
// holds one process-global hit counter per fault id, so a save running beside an armed save.temp-write
// consumes that injection — this class dies on a bogus DiskFullException and the arming test sees none.
[Collection("VerificationHooks")]
public sealed class DfpMetadataRoundTripTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static readonly Guid Jpeg = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");

    private static async Task<string> SourceJpeg()
    {
        var size = new SizeI(16, 16);
        byte[] bytes = new WicEncoder(new WicFactory()).EncodeWithExifTags(
            SyntheticImage.Bgra8(size.Width, size.Height, seed: 41),
            size,
            TileFormat.Bgra8,
            Jpeg,
            [(274, 3), (0x0213, 2)]
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    [Fact]
    public async Task ExportingAfterAReopen_StillCarriesTheMetadata()
    {
        // The case the carrier could never serve: after a .dfp round trip the source file is gone and
        // there is no frame to copy blocks FROM, only stored bytes. Until the writer side existed this
        // export silently produced a file with no EXIF at all. YCbCrPositioning is the marker because
        // orientation is deliberately normalised on export.
        string source = await SourceJpeg();
        string dfp = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        string exported = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        try
        {
            await using (var engine = NewEngine())
            {
                var opened = await engine.Documents.OpenAsync(source, ct: Ct);
                await engine.Documents.SaveAsync(opened.Document, dfp, ct: Ct);
            }
            File.Delete(source); // nothing may read the original from here on

            await using var reopened = NewEngine();
            var result = await reopened.Documents.OpenAsync(dfp, ct: Ct);
            var service = new Darkraise.Imaging.Formats.Export.ExportService(
                Darkraise.Imaging.Testing.TestEngines.Registry,
                reopened.Color,
                Darkraise.Imaging.Testing.TestEngines.Text
            );

            await service.ExportAsync(
                result.Document.CurrentRevision,
                exported,
                new Darkraise.Imaging.Formats.Export.ExportSettings(
                    Darkraise.Imaging.Formats.FileFormat.Jpeg,
                    new Darkraise.Imaging.Formats.Export.JpegOptions(90, ChromaSubsampling.Y444),
                    null,
                    Darkraise.Imaging.Formats.MetadataPolicy.Preserve,
                    Darkraise.Imaging.Color.ExportColorMode.KeepWorkingProfile
                ),
                null,
                Ct
            );

            var factory = new WicFactory();
            int? marker = new WicDecoder(factory).ReadFrameMetadata(
                await File.ReadAllBytesAsync(exported, Ct),
                frame => WicMetadata.ReadUShortTag(frame, 0x0213)
            );
            Assert.Equal(2, marker);
            int? orientation = new WicDecoder(factory).ReadFrameMetadata(
                await File.ReadAllBytesAsync(exported, Ct),
                frame => WicMetadata.ReadUShortTag(frame, 0x0112)
            );
            Assert.Equal(1, orientation);
        }
        finally
        {
            File.Delete(source);
            File.Delete(dfp);
            File.Delete(exported);
        }
    }

    [Fact]
    public async Task TheExifBlock_IsLiftedOnOpen_StoredAsItsOwnEntry_AndComesBack()
    {
        string source = await SourceJpeg();
        string dfp = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        try
        {
            byte[] written;
            await using (var engine = NewEngine())
            {
                var opened = await engine.Documents.OpenAsync(source, ct: Ct);
                var meta = opened.Document.CurrentRevision.Metadata;

                // The bare block, from its byte-order mark: the form both a fresh open and a reopen give.
                Assert.False(meta.ExifBlock.IsEmpty);
                Assert.True(meta.ExifBlock.Span.StartsWith("II*\0"u8) || meta.ExifBlock.Span.StartsWith("MM\0*"u8));
                written = meta.ExifBlock.ToArray();

                await engine.Documents.SaveAsync(opened.Document, dfp, ct: Ct);
            }

            // The container entry is the interoperability promise, so it is checked directly: a tool
            // that knows nothing about this engine must find EXIF where doc 10 says it is.
            using (var zip = ZipFile.OpenRead(dfp))
            {
                var entry = zip.GetEntry("metadata/exif.bin");
                Assert.NotNull(entry);
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer, Ct);
                Assert.Equal(written, buffer.ToArray());
            }

            await using var reopened = NewEngine();
            var result = await reopened.Documents.OpenAsync(dfp, ct: Ct);

            Assert.Equal(written, result.Document.CurrentRevision.Metadata.ExifBlock.ToArray());
        }
        finally
        {
            File.Delete(source);
            File.Delete(dfp);
        }
    }
}
