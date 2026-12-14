using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Testing;

// A PNG of the pixels carrying an ICC profile in iCCP, written by the default registry's PNG codec.
public static class PngIccFixture
{
    public static byte[] WithProfile(Darkraise.Imaging.Pixels.PixelBuffer pixels, ReadOnlySpan<byte> icc)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        using var output = new MemoryStream();
        CodecRegistry
            .CreateDefault()
            .Encode(
                "png",
                [new EncodeFrame(pixels)],
                output,
                new EncoderOptions { Metadata = new ImageMetadata(IccProfile: icc.ToArray()) }
            );
        return output.ToArray();
    }
}
