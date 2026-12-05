using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifMetadataEncodeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // 0x01 then 0xFF down to 0x00 (XMP specification part 3).
    private static byte[] MagicTrailer() => [1, .. Enumerable.Range(0, 256).Select(i => (byte)(255 - i))];

    private static byte[] Icc() => [.. Enumerable.Range(0, 700).Select(i => (byte)(i * 31))];

    private static byte[] Xmp()
    {
        var packet = new StringBuilder(
            "<?xpacket begin=\"﻿\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\">"
        );
        while (packet.Length < 560)
            packet.Append("<rdf:Description dc:title=\"gif\"/>");
        packet.Append("</x:xmpmeta><?xpacket end=\"w\"?>");
        byte[] bytes = Encoding.UTF8.GetBytes(packet.ToString());
        return bytes[..600];
    }

    private static IEnumerable<EncodeFrame> TwoFrames() =>
        Enumerable
            .Range(0, 2)
            .Select(k =>
            {
                var bytes = new byte[6 * 4 * 4];
                for (int o = 0; o < bytes.Length; o += 4)
                    (bytes[o], bytes[o + 1], bytes[o + 2], bytes[o + 3]) = ((byte)(k * 100), 50, (byte)o, 255);
                return new EncodeFrame(PixelBuffer.Wrap(bytes, 6, 4, PixelFormat.Bgra8, 24), TimeSpan.FromMilliseconds(100));
            });

    private static int IndexOf(byte[] file, ReadOnlySpan<byte> pattern) => file.AsSpan().IndexOf(pattern);

    [Theory]
    [InlineData(GifPaletteMode.Local)]
    [InlineData(GifPaletteMode.Global)]
    public void Icc_and_xmp_round_trip(GifPaletteMode mode)
    {
        byte[] icc = Icc();
        byte[] xmp = Xmp();
        using var output = new MemoryStream();

        new GifCodec().Encode(
            TwoFrames(),
            output,
            new GifEncoderOptions { Palette = mode, Metadata = new ImageMetadata(IccProfile: icc, Xmp: xmp) },
            Ct
        );

        byte[] file = output.ToArray();
        GifListing listing = GifTestReader.List(file);
        Assert.Equal(["NETSCAPE2.0", "ICCRGBG1012", "XMP DataXMP"], listing.Applications.Select(a => a.Identifier));
        Assert.Equal([.. xmp, .. MagicTrailer()], listing.Applications[2].Payload);
        int firstControl = IndexOf(file, [0x21, 0xF9, 0x04]);
        Assert.True(IndexOf(file, "XMP DataXMP"u8) < firstControl);
        Assert.True(IndexOf(file, "ICCRGBG1012"u8) < IndexOf(file, "XMP DataXMP"u8));
        Assert.True(IndexOf(file, "NETSCAPE2.0"u8) < IndexOf(file, "ICCRGBG1012"u8));
        ImageInfo info = new GifCodec().Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct);
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(xmp, info.Xmp);
        Assert.Equal(2, GifTestReader.Read(file).Frames.Count);
    }

    // Options that are not GifEncoderOptions encode with the defaults but keep their metadata, as PNG and JPEG do.
    [Fact]
    public void Plain_encoder_options_keep_their_metadata()
    {
        byte[] icc = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
        byte[] xmp = Xmp();
        using var output = new MemoryStream();

        new GifCodec().Encode(
            TwoFrames(),
            output,
            new EncoderOptions { Metadata = new ImageMetadata(IccProfile: icc, Xmp: xmp) },
            Ct
        );

        ImageInfo info = new GifCodec().Identify(ByteSource.FromMemory(output.ToArray()), DecodeLimits.Default, Ct);
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(xmp, info.Xmp);
    }

    [Theory]
    [InlineData(GifPaletteMode.Local)]
    [InlineData(GifPaletteMode.Global)]
    public void Xmp_with_a_zero_byte_is_refused(GifPaletteMode mode)
    {
        byte[] xmp = Xmp();
        xmp[100] = 0;
        using var output = new MemoryStream();

        Assert.Throws<ArgumentException>(() =>
            new GifCodec().Encode(
                TwoFrames(),
                output,
                new GifEncoderOptions { Palette = mode, Metadata = new ImageMetadata(Xmp: xmp) },
                Ct
            )
        );

        Assert.Equal(0, output.Length);
    }
}
