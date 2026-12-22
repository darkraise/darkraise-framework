using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// The TIFF codec's directory walk, page tags and metadata under NativeAOT: a big-endian file of two pages, the first
// 3x2 RGB at 16 bits with orientation 6, XMP and an Exif directory, the second 1x1 gray.
internal static class TiffChecks
{
    private const string Module = "Imaging/Codecs/Tiff";

    private static readonly byte[] Sample = Convert.FromHexString(
        "4D4D002A00000008000C01000003000000010003000001010003000000010002000001020003000000030000009E0103000300000001"
            + "000100000106000300000001000200000111000400000001000000F001120003000000010006000001150003000000010003000001"
            + "160003000000010002000001170004000000010000002402BC000100000025000000A48769000400000001000000CA000001140010"
            + "001000103C783A786D706D65746120786D6C6E733A783D2761646F62653A6E733A6D6574612F272F3E0000019003000200000014"
            + "000000DC00000000323032363A31323A32322031303A30303A303000000102030405060708090A0B0C0D0E0F1011121314151617"
            + "18191A1B1C1D1E1F2021222300090100000300000001000100000101000300000001000100000102000300000001000800000103"
            + "000300000001000100000106000300000001000100000111000400000001000001860115000300000001000100000116000300"
            + "000001000100000117000400000001000000010000000080"
    );

    internal static void Register(List<Check> checks)
    {
        checks.Add(new(Module, "TIFF identify reads pages, tags and metadata", Identify));
    }

    private static void Identify(CheckContext context)
    {
        var codec = new TiffCodec();
        context.Require(codec.Sniff(Sample), "the sample's header was not sniffed");
        ImageInfo info;
        using (IByteSource source = ByteSource.FromMemory(Sample))
            info = codec.Identify(source, DecodeLimits.Default, CancellationToken.None);

        context.Require(info.Width == 3 && info.Height == 2, $"size {info.Width}x{info.Height}, not 3x2");
        context.Require(info.PixelFormat == PixelFormat.Rgb16, $"format {info.PixelFormat}, not Rgb16");
        context.Require(info.BitsPerSample == 16, $"{info.BitsPerSample} bits a sample, not 16");
        context.Require(info.FrameCount == 2, $"{info.FrameCount} pages, not 2");
        context.Require(info.Orientation == 6, $"orientation {info.Orientation}, not 6");
        context.Require(
            info.Xmp is { } xmp && xmp.AsSpan().SequenceEqual("<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"u8),
            "the XMP packet was not read as stored"
        );
        context.Require(info.Exif is { Length: > 8 } exif && exif.AsSpan().StartsWith("MM\0*"u8), "no big-endian EXIF block");
        context.Require(info.IccProfile is null && info.Iptc is null, "a block the sample does not hold was read");

        byte[] oldJpeg = (byte[])Sample.Clone();
        oldJpeg[0x37] = 6;
        try
        {
            using IByteSource source = ByteSource.FromMemory(oldJpeg);
            codec.Identify(source, DecodeLimits.Default, CancellationToken.None);
            context.Require(false, "old-style JPEG was not refused");
        }
        catch (UnsupportedFormatException e)
        {
            context.Require(e.Message.Contains("Compression 6", StringComparison.Ordinal), e.Message);
        }
    }
}
