using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Imaging.Codecs.Jpeg;

public sealed class JpegEncodeMetadataTests
{
    // IFD0 at 8: Make "ABC" (0x010F) and Orientation 1 (0x0112, junk in the unused value bytes), next IFD 0.
    private static byte[] LittleEndianWithOrientation =>
        [
            0x49,
            0x49,
            0x2A,
            0x00,
            0x08,
            0x00,
            0x00,
            0x00,
            0x02,
            0x00,
            0x0F,
            0x01,
            0x02,
            0x00,
            0x04,
            0x00,
            0x00,
            0x00,
            0x41,
            0x42,
            0x43,
            0x00,
            0x12,
            0x01,
            0x03,
            0x00,
            0x01,
            0x00,
            0x00,
            0x00,
            0x01,
            0x00,
            0xFF,
            0xFF,
            0x00,
            0x00,
            0x00,
            0x00,
        ];

    private static byte[] BigEndianWithOrientation =>
        [
            0x4D,
            0x4D,
            0x00,
            0x2A,
            0x00,
            0x00,
            0x00,
            0x08,
            0x00,
            0x02,
            0x01,
            0x0F,
            0x00,
            0x02,
            0x00,
            0x00,
            0x00,
            0x04,
            0x41,
            0x42,
            0x43,
            0x00,
            0x01,
            0x12,
            0x00,
            0x03,
            0x00,
            0x00,
            0x00,
            0x01,
            0x00,
            0x01,
            0xFF,
            0xFF,
            0x00,
            0x00,
            0x00,
            0x00,
        ];

    // IFD0 at 8: Make (0x010F) and Software (0x0131), next IFD 0x2A, then one trailing byte: 39 bytes, odd.
    private static byte[] LittleEndianWithoutOrientation =>
        [
            0x49,
            0x49,
            0x2A,
            0x00,
            0x08,
            0x00,
            0x00,
            0x00,
            0x02,
            0x00,
            0x0F,
            0x01,
            0x02,
            0x00,
            0x04,
            0x00,
            0x00,
            0x00,
            0x41,
            0x42,
            0x43,
            0x00,
            0x31,
            0x01,
            0x02,
            0x00,
            0x04,
            0x00,
            0x00,
            0x00,
            0x58,
            0x59,
            0x5A,
            0x00,
            0x2A,
            0x00,
            0x00,
            0x00,
            0x77,
        ];

    [Fact]
    public void Stamp_cases()
    {
        // 1. Tag present: the entry is rewritten as SHORT, count 1, in the block's byte order; nothing else changes.
        byte[] little = LittleEndianWithOrientation;
        byte[] littleExpected = LittleEndianWithOrientation;
        new byte[] { 0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x00, 0x00, 0x00 }.CopyTo(littleExpected, 22);
        Assert.Equal(littleExpected, JpegExifOrientation.Stamp(little, 6));

        byte[] big = BigEndianWithOrientation;
        byte[] bigExpected = BigEndianWithOrientation;
        new byte[] { 0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x00, 0x06, 0x00, 0x00 }.CopyTo(bigExpected, 22);
        Assert.Equal(bigExpected, JpegExifOrientation.Stamp(big, 6));

        // 2. Tag absent, orientation 1: unchanged.
        Assert.Equal(LittleEndianWithoutOrientation, JpegExifOrientation.Stamp(LittleEndianWithoutOrientation, 1));

        // 3. Tag absent, orientation 6: IFD0 copied to offset 40 with the entry in tag order, header repointed.
        byte[] appended =
        [
            0x49,
            0x49,
            0x2A,
            0x00,
            0x28,
            0x00,
            0x00,
            0x00,
            0x02,
            0x00,
            0x0F,
            0x01,
            0x02,
            0x00,
            0x04,
            0x00,
            0x00,
            0x00,
            0x41,
            0x42,
            0x43,
            0x00,
            0x31,
            0x01,
            0x02,
            0x00,
            0x04,
            0x00,
            0x00,
            0x00,
            0x58,
            0x59,
            0x5A,
            0x00,
            0x2A,
            0x00,
            0x00,
            0x00,
            0x77,
            0x00,
            0x03,
            0x00,
            0x0F,
            0x01,
            0x02,
            0x00,
            0x04,
            0x00,
            0x00,
            0x00,
            0x41,
            0x42,
            0x43,
            0x00,
            0x12,
            0x01,
            0x03,
            0x00,
            0x01,
            0x00,
            0x00,
            0x00,
            0x06,
            0x00,
            0x00,
            0x00,
            0x31,
            0x01,
            0x02,
            0x00,
            0x04,
            0x00,
            0x00,
            0x00,
            0x58,
            0x59,
            0x5A,
            0x00,
            0x2A,
            0x00,
            0x00,
            0x00,
        ];
        Assert.Equal(appended, JpegExifOrientation.Stamp(LittleEndianWithoutOrientation, 6));

        // 4. No EXIF: exactly the 26-byte block for orientation 6, and nothing for orientation 1.
        byte[] minimal =
        [
            0x49,
            0x49,
            0x2A,
            0x00,
            0x08,
            0x00,
            0x00,
            0x00,
            0x01,
            0x00,
            0x12,
            0x01,
            0x03,
            0x00,
            0x01,
            0x00,
            0x00,
            0x00,
            0x06,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
        ];
        Assert.Equal(minimal, JpegExifOrientation.Stamp(null, 6));
        Assert.Null(JpegExifOrientation.Stamp(null, 1));

        // A block that does not parse as TIFF, or whose IFD0 runs past its end, is written unchanged.
        byte[] notTiff = [0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09];
        Assert.Equal(notTiff, JpegExifOrientation.Stamp(notTiff, 6));
        byte[] truncated = LittleEndianWithOrientation[..30];
        Assert.Equal(truncated, JpegExifOrientation.Stamp(truncated, 6));
    }

    [Fact]
    public void Round_trip_metadata()
    {
        var random = new Random(28);
        byte[] exif = LittleEndianWithOrientation;
        byte[] xmp = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF/></x:xmpmeta>"u8.ToArray();
        byte[] icc = new byte[70_000];
        random.NextBytes(icc);
        byte[] iptc = [0x1C, 0x02, 0x00, 0x00, 0x02, 0x00, 0x04, 0x1C, 0x02, 0x05, 0x00, 0x03, 0x41, 0x42, 0x43];
        using var buffer = Gradient(PixelFormat.Rgb8, 16, 16);
        buffer.Orientation = 3;

        byte[] file = Encode(buffer, new ImageMetadata(IccProfile: icc, Exif: exif, Xmp: xmp, Iptc: iptc));
        ImageInfo info = new JpegCodec().Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);

        byte[] exifExpected = LittleEndianWithOrientation;
        exifExpected[30] = 3;
        exifExpected[32] = 0;
        exifExpected[33] = 0;
        Assert.Equal(exifExpected, info.Exif);
        Assert.Equal(3, info.Orientation);
        Assert.Equal(xmp, info.Xmp);
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(iptc, info.Iptc);
    }

    [Theory]
    [InlineData("exif", 65_527, false)]
    [InlineData("exif", 65_528, true)]
    [InlineData("xmp", 65_502, false)]
    [InlineData("xmp", 65_503, true)]
    [InlineData("iptc", 65_506, false)]
    [InlineData("iptc", 65_507, true)]
    [InlineData("icc", 16_707_345, false)]
    [InlineData("icc", 16_707_346, true)]
    public void Limits_refuse_before_writing(string block, int size, bool refused)
    {
        // Zero bytes do not parse as TIFF, so the stamp leaves an EXIF block of this size as it is.
        byte[] data = new byte[size];
        var metadata = block switch
        {
            "exif" => new ImageMetadata(Exif: data),
            "xmp" => new ImageMetadata(Xmp: data),
            "iptc" => new ImageMetadata(Iptc: data),
            _ => new ImageMetadata(IccProfile: data),
        };
        using var buffer = Gradient(PixelFormat.Gray8, 8, 8);
        using var output = new MemoryStream();
        var options = new JpegEncoderOptions { Metadata = metadata };

        if (refused)
        {
            Assert.Throws<ArgumentException>(() =>
                new JpegCodec().Encode([new EncodeFrame(buffer)], output, options, CancellationToken.None)
            );
            Assert.Equal(0, output.Length);
        }
        else
        {
            new JpegCodec().Encode([new EncodeFrame(buffer)], output, options, CancellationToken.None);
            Assert.True(output.Length > size);
        }
    }

    [Fact]
    public void Codec_orientation_case_4()
    {
        using var buffer = Gradient(PixelFormat.Rgb8, 8, 8);
        buffer.Orientation = 3;

        byte[] file = Encode(buffer, null);

        byte[] app1 =
        [
            0xFF,
            0xE1,
            0x00,
            0x22,
            0x45,
            0x78,
            0x69,
            0x66,
            0x00,
            0x00,
            0x49,
            0x49,
            0x2A,
            0x00,
            0x08,
            0x00,
            0x00,
            0x00,
            0x01,
            0x00,
            0x12,
            0x01,
            0x03,
            0x00,
            0x01,
            0x00,
            0x00,
            0x00,
            0x03,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
        ];
        // SOI and the 18-byte JFIF APP0 come first.
        Assert.Equal(app1, file[20..(20 + app1.Length)]);
    }

    private static byte[] Encode(PixelBuffer buffer, ImageMetadata? metadata)
    {
        using var output = new MemoryStream();
        new JpegCodec().Encode(
            [new EncodeFrame(buffer)],
            output,
            new JpegEncoderOptions { Metadata = metadata },
            CancellationToken.None
        );
        return output.ToArray();
    }

    private static PixelBuffer Gradient(PixelFormat format, int width, int height)
    {
        var buffer = PixelBuffer.Allocate(width, height, format);
        int channels = format.BytesPerPixel(0);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            for (int c = 0; c < channels; c++)
                row[(x * channels) + c] = (byte)((x * 13) + (y * 7) + (c * 50));
        }
        return buffer;
    }
}
