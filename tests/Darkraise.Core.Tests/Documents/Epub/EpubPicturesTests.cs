using Darkraise.Documents.Epub;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Testing;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubPicturesTests
{
    private static readonly byte[] s_jpegStart = [0xFF, 0xD8, 0xFF];

    [Theory]
    [InlineData("jpeg2000", true)]
    [InlineData("bmp", false)]
    public void Photographs_become_JPEG_and_drawings_PNG(string format, bool isJpeg)
    {
        byte[] converted = Convert(Encode(format));

        Assert.Equal(isJpeg, converted.AsSpan().StartsWith(s_jpegStart));
    }

    [Fact]
    public void A_packed_JPEG_that_lost_its_notes_still_has_its_picture()
    {
        byte[] jpeg = Encode("jpeg"),
            exif = [0xFF, 0xE1, 0, 22, .. "Exif\0\0II*\0\u0008\0\0\0\0\0\0\0\0\0"u8];
        jpeg = [.. jpeg[..2], .. exif, .. jpeg[2..]];
        using var output = new MemoryStream();
        using (IByteSource source = ByteSource.FromMemory(jpeg))
            Assert.True(
                new JpegXlCodec().TryRecompressJpeg(
                    source,
                    output,
                    null,
                    DecodeLimits.Default,
                    TestContext.Current.CancellationToken
                )
            );
        byte[] packed = output.ToArray();
        Assert.Equal(jpeg, Convert(packed));
        int box = packed.AsSpan().IndexOf("Exif"u8);
        Assert.True(box > 0);
        "free"u8.CopyTo(packed.AsSpan(box));

        byte[] converted = Convert(packed);

        Assert.NotEqual(jpeg, converted);
        Assert.True(converted.AsSpan().StartsWith(s_jpegStart));
    }

    private static byte[] Convert(byte[] picture)
    {
        byte[]? converted = EpubPictures.Convert(picture, TestContext.Current.CancellationToken);
        Assert.NotNull(converted);
        return converted;
    }

    private static byte[] Encode(string format)
    {
        using PixelBuffer picture = PixelBuffer.Allocate(32, 32, PixelFormat.Rgba8);
        for (int y = 0; y < picture.Height; y++)
            picture.GetRow(0, y).Fill(0xFF);
        using var output = new MemoryStream();
        CodecRegistry
            .CreateDefault()
            .Encode(format, [new EncodeFrame(picture)], output, new EncoderOptions(), TestContext.Current.CancellationToken);
        return output.ToArray();
    }
}
