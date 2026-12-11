using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Formats;

[Collection("VerificationHooks")]
public sealed class ExportJpegTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ExportSettings Jpeg(MetadataPolicy policy) =>
        new("jpeg", new JpegOptions(100, ChromaSubsampling.Y444), Resize: null, policy, ExportColorMode.KeepWorkingProfile);

    private static string TempPath() => Path.Combine(Path.GetTempPath(), $"darkraise-export-{Guid.NewGuid():N}.jpg");

    [Fact]
    public async Task Oversize_xmp_dropped_with_warning()
    {
        byte[] xmp = new byte[200_000];
        Array.Fill(xmp, (byte)' ');
        var size = new SizeI(8, 8);
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size),
            new DocumentMetadata { XmpBlock = xmp }
        );
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), TestEngines.Text);
        string path = TempPath();
        try
        {
            var result = await service.ExportAsync(revision, path, Jpeg(MetadataPolicy.Preserve), null, Ct);

            ImageInfo info = new JpegCodec().Identify(
                ByteSource.FromMemory(await File.ReadAllBytesAsync(path, Ct)),
                DecodeLimits.Default,
                Ct
            );
            Assert.Null(info.Xmp);
            var warning = Assert.Single(result.Warnings, w => w.Code != "export.metadata-unreadable");
            Assert.Contains(
                "Xmp",
                Assert.Single(result.Warnings, w => w.Code == "export.metadata-unreadable").Message,
                StringComparison.Ordinal
            );
            Assert.Equal("export.metadata-not-carried", warning.Code);
            Assert.Contains("XMP", warning.Message, StringComparison.Ordinal);
            Assert.Contains("200000", warning.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Orientation_six_exports_upright()
    {
        // Stored 4x2; orientation 6 means the stored image is shown rotated 90 degrees clockwise.
        const int width = 4,
            height = 2;
        using var stored = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = stored.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                row[x * 3] = (byte)(60 + (x * 30));
                row[(x * 3) + 1] = (byte)(90 + (y * 40));
                row[(x * 3) + 2] = (byte)(150 - (x * 15) - (y * 20));
            }
        }
        stored.Orientation = 6;
        string source = TempPath();
        string destination = TempPath();
        await using var engine = TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        try
        {
            await using (var file = File.Create(source))
                new JpegCodec().Encode(
                    [new EncodeFrame(stored)],
                    file,
                    new JpegEncoderOptions { Quality = 100, Subsampling = ChromaSubsampling.Y444 },
                    Ct
                );
            var opened = await engine.Documents.OpenAsync(source, ct: Ct);
            using var pin = opened.Document.PinForComposite();

            await engine.Export.ExportAsync(pin.Revision, destination, Jpeg(MetadataPolicy.Preserve), null, Ct);

            byte[] exported = await File.ReadAllBytesAsync(destination, Ct);
            var codec = new JpegCodec();
            ImageInfo info = codec.Identify(ByteSource.FromMemory(exported), DecodeLimits.Default, Ct);
            Assert.Equal(1, info.Orientation);
            using var upright = CodecRegistry
                .CreateDefault()
                .DecodeToBuffer(ByteSource.FromMemory(exported), target: PixelFormat.Rgb8, cancellationToken: Ct);
            Assert.Equal(height, upright.Width);
            Assert.Equal(width, upright.Height);
            int maxDifference = 0;
            for (int y = 0; y < width; y++)
            {
                ReadOnlySpan<byte> row = upright.GetRow(0, y);
                for (int x = 0; x < height; x++)
                {
                    // Rotating clockwise: upright (x, y) is stored (y, height - 1 - x).
                    ReadOnlySpan<byte> expected = stored.GetRow(0, height - 1 - x).Slice(y * 3, 3);
                    for (int c = 0; c < 3; c++)
                        maxDifference = Math.Max(maxDifference, Math.Abs(row[(x * 3) + c] - expected[c]));
                }
            }
            Assert.True(maxDifference <= 8, $"max channel difference {maxDifference}");
        }
        finally
        {
            File.Delete(source);
            File.Delete(destination);
        }
    }
}
