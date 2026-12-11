using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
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

namespace Darkraise.Imaging.Tests.Codecs.Png;

[Collection("VerificationHooks")]
public sealed class PngMetadataEncodeTests
{
    private static readonly PngCodec Codec = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly byte[] Icc = [.. Enumerable.Range(0, 300).Select(i => (byte)(i * 7))];

    private static readonly byte[] Xmp = Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">png</x:xmpmeta>");

    // Little-endian TIFF header and IFD0 holding orientation 3 (value at byte 18) and YCbCrPositioning 2.
    private static byte[] ExifWithOrientation() =>
        [
            .. "II"u8,
            0x2A,
            0,
            8,
            0,
            0,
            0,
            2,
            0,
            0x12,
            0x01,
            3,
            0,
            1,
            0,
            0,
            0,
            3,
            0,
            0,
            0,
            0x13,
            0x02,
            3,
            0,
            1,
            0,
            0,
            0,
            2,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
        ];

    // The same block with YCbCrPositioning alone.
    private static byte[] ExifWithoutOrientation() =>
        [.. "II"u8, 0x2A, 0, 8, 0, 0, 0, 1, 0, 0x13, 0x02, 3, 0, 1, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0];

    public static TheoryData<bool, bool> Rows() =>
        new()
        {
            { true, true },
            { true, false },
            { false, true },
            { false, false },
        };

    [Theory]
    [MemberData(nameof(Rows))]
    public void Metadata_WrittenBeforeImageData(bool palette, bool withOrientationTag)
    {
        using PixelBuffer frame = palette ? FewColours() : ManyColours();
        frame.Orientation = withOrientationTag ? 6 : 1;
        byte[] exif = withOrientationTag ? ExifWithOrientation() : ExifWithoutOrientation();
        var options = new PngEncoderOptions { Metadata = new ImageMetadata(Icc, exif, Xmp) };

        byte[] file = Encode([new EncodeFrame(frame)], options);

        var chunks = Chunks(file);
        string[] types = [.. chunks.Select(c => c.Type)];
        Assert.Equal(palette, types.Contains("PLTE"));
        int iccp = Array.IndexOf(types, "iCCP");
        int exifAt = Array.IndexOf(types, "eXIf");
        int itxt = Array.IndexOf(types, "iTXt");
        int firstImage = Array.FindIndex(types, t => t is "PLTE" or "tRNS" or "IDAT");
        Assert.Equal("IHDR", types[0]);
        Assert.True(0 < iccp && iccp < exifAt && exifAt < itxt && itxt < firstImage, string.Join(" ", types));
        byte[] iccpBody = chunks[iccp].Body;
        Assert.Equal([.. "ICC Profile"u8, 0, 0], iccpBody[..13]);
        byte[] itxtBody = chunks[itxt].Body;
        Assert.Equal([.. "XML:com.adobe.xmp"u8, 0, 0, 0, 0, 0, .. Xmp], itxtBody);

        ImageInfo info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
        Assert.Equal(Icc, info.IccProfile);
        Assert.Equal(Xmp, info.Xmp);
        byte[] expected = exif;
        if (withOrientationTag)
            expected[18] = 6;
        Assert.Equal(expected, info.Exif);
        Assert.Equal(frame.Orientation, info.Orientation);
    }

    [Fact]
    public void Apng_StampsFrameZeroOrientation()
    {
        using PixelBuffer first = FewColours();
        using PixelBuffer second = ManyColours(width: 8, height: 8);
        first.Orientation = 6;

        byte[] file = Encode(
            [new EncodeFrame(first, TimeSpan.FromMilliseconds(50)), new EncodeFrame(second, TimeSpan.FromMilliseconds(50))],
            new PngEncoderOptions()
        );

        string[] types = [.. Chunks(file).Select(c => c.Type)];
        Assert.Contains("acTL", types);
        Assert.True(Array.IndexOf(types, "acTL") < Array.IndexOf(types, "eXIf"), string.Join(" ", types));
        ImageInfo info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
        Assert.Equal(6, info.Orientation);
        Assert.Equal(6, ExifOrientation.Read(info.Exif));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Export_Preserve_CarriesExifAndXmp(bool withIptc)
    {
        var size = new SizeI(8, 8);
        byte[] exif = ExifWithOrientation();
        exif[18] = 6;
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            size,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(size),
            new DocumentMetadata
            {
                ExifBlock = exif,
                XmpBlock = Xmp,
                IptcBlock = withIptc ? new byte[] { 0x1C, 2, 0, 0, 0 } : ReadOnlyMemory<byte>.Empty,
            }
        );
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-export-{Guid.NewGuid():N}.png");
        try
        {
            var settings = new ExportSettings(
                "png",
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                MetadataPolicy.Preserve,
                ExportColorMode.KeepWorkingProfile
            );
            var result = await service.ExportAsync(revision, path, settings, null, Ct);

            byte[] file = await File.ReadAllBytesAsync(path, Ct);
            ImageInfo info = Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
            Assert.NotNull(info.Exif);
            Assert.Equal(1, info.Orientation);
            Assert.Equal(1, ExifOrientation.Read(info.Exif));
            Assert.Equal(Xmp, info.Xmp);
            Assert.Contains("eXIf", Chunks(file).Select(c => c.Type));
            if (withIptc)
            {
                var warning = Assert.Single(result.Warnings, w => w.Code != "export.metadata-unreadable");
                Assert.Contains(
                    "Xmp",
                    Assert.Single(result.Warnings, w => w.Code == "export.metadata-unreadable").Message,
                    StringComparison.Ordinal
                );
                Assert.Equal("export.metadata-not-carried", warning.Code);
                Assert.Contains("IPTC", warning.Message, StringComparison.Ordinal);
                Assert.DoesNotContain("EXIF", warning.Message, StringComparison.Ordinal);
                Assert.DoesNotContain("XMP", warning.Message, StringComparison.Ordinal);
            }
            else
            {
                Assert.DoesNotContain(result.Warnings, w => w.Code == "export.metadata-not-carried");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Encode(IEnumerable<EncodeFrame> frames, PngEncoderOptions options)
    {
        using var output = new MemoryStream();
        Codec.Encode(frames, output, options, CancellationToken.None);
        return output.ToArray();
    }

    // Four colours, so the automatic form is a palette.
    private static PixelBuffer FewColours()
    {
        var buffer = PixelBuffer.Allocate(8, 8, PixelFormat.Rgba8);
        for (int y = 0; y < 8; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < 8; x++)
            {
                int c = (x + y) % 4;
                row[x * 4] = (byte)(c * 80);
                row[(x * 4) + 1] = (byte)(200 - (c * 40));
                row[(x * 4) + 2] = (byte)(c * 30);
                row[(x * 4) + 3] = 255;
            }
        }
        return buffer;
    }

    // Opaque, not gray, and more than 256 colours, so the automatic form is RGB.
    private static PixelBuffer ManyColours(int width = 20, int height = 20)
    {
        var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                row[x * 4] = (byte)(x * 12);
                row[(x * 4) + 1] = (byte)(y * 12);
                row[(x * 4) + 2] = (byte)(x + y);
                row[(x * 4) + 3] = 255;
            }
        }
        return buffer;
    }

    private static List<(string Type, byte[] Body)> Chunks(byte[] file)
    {
        var chunks = new List<(string, byte[])>();
        int pos = 8;
        while (pos + 12 <= file.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(pos));
            chunks.Add((Encoding.ASCII.GetString(file, pos + 4, 4), file.AsSpan(pos + 8, length).ToArray()));
            pos += 12 + length;
        }
        return chunks;
    }

    [Fact]
    public void Registry_PlainEncoderOptions_KeepTheirMetadata()
    {
        using PixelBuffer image = FewColours();
        using var output = new MemoryStream();
        var options = new EncoderOptions { Metadata = new ImageMetadata(Icc, ExifWithOrientation(), Xmp) };

        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(image)], output, options, Ct);

        string[] types = [.. Chunks(output.ToArray()).Select(c => c.Type)];
        Assert.Contains("iCCP", types);
        Assert.Contains("eXIf", types);
        Assert.Contains("iTXt", types);
    }

    // IFD0 with one orientation entry and no 4-byte next-IFD pointer: Read sees 6, so Stamp must rewrite it.
    [Fact]
    public void ExifStamp_RewritesEveryEntryReadSees()
    {
        byte[] exif = [.. "II"u8, 0x2A, 0, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0];
        Assert.Equal(6, ExifOrientation.Read(exif));

        byte[]? stamped = ExifOrientation.Stamp(exif, 1);

        Assert.Equal(1, ExifOrientation.Read(stamped));
        Assert.Equal(6, ExifOrientation.Read(exif));
    }
}
