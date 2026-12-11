using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats.Png;
using Darkraise.Imaging.Tiles;
using Darkraise.IO;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// MetadataPolicy end to end (FR-FILE-12): the source's blocks are lifted into a carrier the DOCUMENT
// owns at open, and re-injected at export. The EXIF orientation tag is the observable marker for the
// EXIF block as a whole — it survives the round trip only if the blocks did.
//
// The document carrying the blocks rather than the source path is the owner decision of 2026-08-09,
// and every test here deletes the source file before exporting, which is precisely what that decision
// buys: an export cannot depend on the original still being there.
[Collection("VerificationHooks")]
public sealed class MetadataPreserveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static readonly Guid Jpeg = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
    private static readonly Guid Tiff = new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3");

    // YCbCrPositioning, an ordinary EXIF ushort that nothing in the pipeline rewrites. It is the marker
    // for "the block was carried", deliberately NOT orientation: the export normalises orientation to 1
    // on purpose, so using it here would measure the very thing under repair.
    private const ushort MarkerTag = 0x0213;
    private const ushort MarkerValue = 2;

    // A source file carrying EXIF orientation 3 plus the marker tag. Symmetric dimensions keep the bake
    // from swapping them, so the surface stays 16x16 whatever the orientation says.
    private static async Task<string> SourceWithOrientation(Guid container, string extension)
    {
        var size = new SizeI(16, 16);
        byte[] px = SyntheticImage.Bgra8(size.Width, size.Height, seed: 41);
        byte[] bytes = new WicEncoder(new WicFactory()).EncodeWithExifTags(
            px,
            size,
            TileFormat.Bgra8,
            container,
            [(274, 3), (MarkerTag, MarkerValue)]
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        return path;
    }

    // The marker as the exported file reports it, or null when the block did not survive.
    private static async Task<int?> MarkerOf(string path)
    {
        var factory = new WicFactory();
        return WicProbe.ReadUShortTag(factory, await File.ReadAllBytesAsync(path, Ct), MarkerTag);
    }

    private static async Task<int> OrientationOf(string path, TileStore store)
    {
        var decoded = new WicDecoder(new WicFactory()).Decode(
            await File.ReadAllBytesAsync(path, Ct),
            store,
            out _,
            out var delta
        );
        try
        {
            return decoded.ExifOrientation;
        }
        finally
        {
            delta.ReleaseAfters();
            delta.Dispose();
        }
    }

    private static ExportSettings Settings(string format, MetadataPolicy policy) =>
        new(
            format,
            format switch
            {
                "jpeg" => new JpegOptions(90, ChromaSubsampling.Y444),
                "tiff" => new TiffOptions(TiffCompression.Zip, PixelDepthOption.Bpc8),
                _ => new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
            },
            null,
            policy,
            ExportColorMode.KeepWorkingProfile
        );

    [Fact]
    public async Task OpenAsync_LiftsTheSourcesBlocksOntoTheDocument()
    {
        // The blocks are the whole point of the owner's storage decision: small, and independent of the
        // source file. Asserting an upper bound is what keeps a regression to "carry the whole file"
        // visible — a 16x16 JPEG source is itself larger than the bound.
        await using var engine = NewEngine();
        string path = await SourceWithOrientation(Jpeg, "jpg");
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            var exif = result.Document.CurrentRevision.Metadata.ExifBlock;

            Assert.InRange(exif.Length, 1, 8 * 1024);
            Assert.True(exif.Span.StartsWith("II*\0"u8) || exif.Span.StartsWith("MM\0*"u8));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task OpenAsync_APngSource_CarriesNoBlocks()
    {
        // A PNG with no iCCP, eXIf or XMP iTXt chunk gives the document nothing to carry, so it must hold no
        // blocks rather than empty ones that look like preserved metadata.
        await using var engine = NewEngine();
        var size = new SizeI(8, 8);
        byte[] png = TestPng.Encode(SyntheticImage.Bgra8(size.Width, size.Height, seed: 5), size, TileFormat.Bgra8);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, png, Ct);
        try
        {
            var result = await engine.Documents.OpenAsync(path, ct: Ct);
            var metadata = result.Document.CurrentRevision.Metadata;

            Assert.True(metadata.ExifBlock.IsEmpty && metadata.XmpBlock.IsEmpty && metadata.IptcBlock.IsEmpty);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(MetadataPolicy.Preserve, 2)]
    [InlineData(MetadataPolicy.StripAll, null)]
    public async Task Export_HonoursThePolicy_AfterTheSourceFileIsGone(MetadataPolicy policy, int? expected)
    {
        await using var engine = NewEngine();
        string source = await SourceWithOrientation(Jpeg, "jpg");
        var result = await engine.Documents.OpenAsync(source, ct: Ct);
        Assert.Equal(3, await OrientationOf(source, engine.Store)); // control: the source really has it
        File.Delete(source); // the decisive step: nothing may read the original from here on

        string destination = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        var service = new ExportService(TestEngines.Registry, engine.Color, TestEngines.Text);
        try
        {
            await service.ExportAsync(result.Document.CurrentRevision, destination, Settings("jpeg", policy), null, Ct);

            // Orientation is normalised either way; the MARKER is what says whether the block came.
            Assert.Equal(1, await OrientationOf(destination, engine.Store));
            Assert.Equal(expected, await MarkerOf(destination));
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Theory]
    [InlineData("jpeg", "jpg")]
    [InlineData("tiff", "tif")]
    public async Task Export_Preserve_StampsOrientationUpright_BecauseThePixelsAlreadyAre(string format, string extension)
    {
        // The decoder BAKES the source's orientation into the pixels at ingest, so the surface is
        // always upright and DocumentMetadata.ExifOrientation records what was applied, not what to
        // apply. Carrying the source's EXIF block through verbatim therefore re-attaches a rotation
        // that has already happened, and every viewer applies it a second time — the exported photo
        // shows up rotated. The export has to stamp orientation 1 over whatever the blocks carried.
        await using var engine = NewEngine();
        string source = await SourceWithOrientation(Jpeg, "jpg");
        var result = await engine.Documents.OpenAsync(source, ct: Ct);
        Assert.Equal(3, await OrientationOf(source, engine.Store)); // control: the source really has it
        File.Delete(source);

        string destination = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.{extension}");
        var service = new ExportService(TestEngines.Registry, engine.Color, TestEngines.Text);
        try
        {
            await service.ExportAsync(
                result.Document.CurrentRevision,
                destination,
                Settings(format, MetadataPolicy.Preserve),
                null,
                Ct
            );

            Assert.Equal(1, await OrientationOf(destination, engine.Store));
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Fact]
    public async Task Export_Preserve_FromAPngWithRotatedExif_StampsOrientationUpright()
    {
        // A PNG's eXIf is stored on the document, and its pixels are never rotated by the open, so the
        // block's orientation must not reach the export: the exported frame is upright, stamped 1.
        await using var engine = NewEngine();
        byte[] exif =
        [
            .. "II"u8,
            .. new byte[] { 0x2A, 0, 8, 0, 0, 0, 2, 0 },
            .. new byte[] { 0x12, 0x01, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0 },
            .. new byte[] { 0x13, 0x02, 3, 0, 1, 0, 0, 0, (byte)MarkerValue, 0, 0, 0 },
            .. new byte[] { 0, 0, 0, 0 },
        ];
        byte[] png = PngFixture.Encode(
            16,
            16,
            8,
            6,
            false,
            PngFixture.Samples(16, 16, 8, 6),
            extra: [PngFixture.Chunk("eXIf", exif)]
        );
        string source = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(source, png, Ct);
        string destination = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        var service = new ExportService(TestEngines.Registry, engine.Color, TestEngines.Text);
        try
        {
            var result = await engine.Documents.OpenAsync(source, ct: Ct);
            Assert.False(result.Document.CurrentRevision.Metadata.ExifBlock.IsEmpty); // control: the block was stored
            File.Delete(source);

            await service.ExportAsync(
                result.Document.CurrentRevision,
                destination,
                Settings("jpeg", MetadataPolicy.Preserve),
                null,
                Ct
            );

            Assert.Equal(1, await OrientationOf(destination, engine.Store));
        }
        finally
        {
            File.Delete(source);
            File.Delete(destination);
        }
    }

    [Fact]
    public async Task Export_ToADifferentContainer_StillPreserves()
    {
        // The owner decision of 2026-08-09 in its sharpest form: a JPEG opened and exported as TIFF must
        // keep its metadata. Before the cross-container rebuild this returned orientation 1 silently.
        await using var engine = NewEngine();
        string source = await SourceWithOrientation(Jpeg, "jpg");
        var result = await engine.Documents.OpenAsync(source, ct: Ct);
        File.Delete(source);

        string destination = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.tif");
        var service = new ExportService(TestEngines.Registry, engine.Color, TestEngines.Text);
        try
        {
            await service.ExportAsync(
                result.Document.CurrentRevision,
                destination,
                Settings("tiff", MetadataPolicy.Preserve),
                null,
                Ct
            );

            Assert.Equal(MarkerValue, await MarkerOf(destination));
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Fact]
    public async Task Export_ToPngWithPreserve_CarriesExifAndXmp()
    {
        // PNG carries ICC, EXIF and XMP (eXIf and an XMP iTXt), so Preserve keeps the EXIF block with no
        // warning; the export is upright, so its orientation is stamped 1 while the marker tag survives.
        await using var engine = NewEngine();
        string source = await SourceWithOrientation(Jpeg, "jpg");
        var result = await engine.Documents.OpenAsync(source, ct: Ct);
        File.Delete(source);

        string destination = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        var service = new ExportService(TestEngines.Registry, engine.Color, TestEngines.Text);
        try
        {
            var export = await service.ExportAsync(
                result.Document.CurrentRevision,
                destination,
                Settings("png", MetadataPolicy.Preserve),
                null,
                Ct
            );

            Assert.DoesNotContain(export.Warnings, w => w.Code == "export.metadata-not-carried");
            var info = new PngCodec().Identify(
                ByteSource.FromMemory(await File.ReadAllBytesAsync(destination, Ct)),
                DecodeLimits.Default,
                Ct
            );
            Assert.NotNull(info.Exif);
            Assert.Equal(1, info.Orientation);
            Assert.Equal(MarkerValue, ExifTag(info.Exif, MarkerTag));
        }
        finally
        {
            File.Delete(destination);
        }
    }

    // A SHORT tag of IFD0 in a TIFF-headed EXIF block, or null.
    private static int? ExifTag(byte[] exif, ushort tag)
    {
        bool little = exif[0] == 0x49;
        int U16(int at) =>
            little
                ? BinaryPrimitives.ReadUInt16LittleEndian(exif.AsSpan(at))
                : BinaryPrimitives.ReadUInt16BigEndian(exif.AsSpan(at));
        int ifd = little
            ? BinaryPrimitives.ReadInt32LittleEndian(exif.AsSpan(4))
            : BinaryPrimitives.ReadInt32BigEndian(exif.AsSpan(4));
        int count = U16(ifd);
        for (int i = 0; i < count; i++)
        {
            int entry = ifd + 2 + (i * 12);
            if (U16(entry) == tag)
                return U16(entry + 8);
        }
        return null;
    }

    [Fact]
    public async Task ASourceWithNoMetadata_CarriesNoBlocks_AndExportingItToPngDoesNotWarn()
    {
        // Review finding: the carrier is an ENCODED 1x1 image, so it is several hundred bytes even when
        // the source had no metadata at all. The "is there anything to lose" guard tested the carrier's
        // length, so every PNG export from a JPEG source warned that metadata had been dropped —
        // including documents that never had any. The question has to be put to the source.
        await using var engine = NewEngine();
        var size = new SizeI(8, 8);
        byte[] plain = new WicEncoder(new WicFactory()).EncodeJpeg(
            SyntheticImage.Bgra8(size.Width, size.Height, seed: 12),
            size,
            quality: 90,
            ChromaSubsampling.Y444
        );
        string source = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        await File.WriteAllBytesAsync(source, plain, Ct);
        string destination = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        var service = new ExportService(TestEngines.Registry, engine.Color, TestEngines.Text);
        try
        {
            var result = await engine.Documents.OpenAsync(source, ct: Ct);
            var metadata = result.Document.CurrentRevision.Metadata;
            Assert.True(metadata.ExifBlock.IsEmpty && metadata.XmpBlock.IsEmpty && metadata.IptcBlock.IsEmpty);

            var export = await service.ExportAsync(
                result.Document.CurrentRevision,
                destination,
                Settings("png", MetadataPolicy.Preserve),
                null,
                Ct
            );

            Assert.Empty(export.Warnings);
        }
        finally
        {
            File.Delete(source);
            File.Delete(destination);
        }
    }

    [Fact]
    public async Task Export_ToPngWithStripAll_DoesNotWarn()
    {
        // StripAll is trivially satisfied by a container that writes no metadata at all, so warning here
        // would be noise. This is the negative control that keeps the warning specific to Preserve.
        await using var engine = NewEngine();
        string source = await SourceWithOrientation(Jpeg, "jpg");
        var result = await engine.Documents.OpenAsync(source, ct: Ct);
        File.Delete(source);

        string destination = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        var service = new ExportService(TestEngines.Registry, engine.Color, TestEngines.Text);
        try
        {
            var export = await service.ExportAsync(
                result.Document.CurrentRevision,
                destination,
                Settings("png", MetadataPolicy.StripAll),
                null,
                Ct
            );

            Assert.Empty(export.Warnings);
        }
        finally
        {
            File.Delete(destination);
        }
    }

    [Fact]
    public async Task Export_JpegQualityStillApplies_WhenMetadataIsCarried()
    {
        // The metadata rides the same encoder options as quality and subsampling (JpegEncoderOptions with
        // Metadata set), so an export that rebuilt the options to attach the blocks could silently drop them.
        await using var engine = NewEngine();
        string source = await SourceWithOrientation(Tiff, "tif");
        var result = await engine.Documents.OpenAsync(source, ct: Ct);
        File.Delete(source);
        var service = new ExportService(TestEngines.Registry, engine.Color, TestEngines.Text);
        string low = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        string high = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.jpg");
        try
        {
            var revision = result.Document.CurrentRevision;
            await service.ExportAsync(
                revision,
                low,
                Settings("jpeg", MetadataPolicy.Preserve) with
                {
                    Options = new JpegOptions(5, ChromaSubsampling.Y420),
                },
                null,
                Ct
            );
            await service.ExportAsync(
                revision,
                high,
                Settings("jpeg", MetadataPolicy.Preserve) with
                {
                    Options = new JpegOptions(98, ChromaSubsampling.Y444),
                },
                null,
                Ct
            );

            Assert.True(
                new FileInfo(low).Length < new FileInfo(high).Length,
                "the quality knob stopped working once metadata was carried"
            );
        }
        finally
        {
            File.Delete(low);
            File.Delete(high);
        }
    }
}
