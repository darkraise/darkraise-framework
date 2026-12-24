using System.Security.Cryptography;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.AotTests.Modules;

// The JPEG 2000 codec under NativeAOT: small codestreams of each block coder and wavelet with OpenJPEG's samples, the
// boxes of a JP2 file, a halved decode and a region, and the encoder, whose lossy bytes have to be those of the JIT.
internal static class Jpeg2000Checks
{
    private const string Module = "Imaging/Codecs/Jpeg2000";

    // Codestreams of opj_compress 2.5.4 and, for the last, of OpenJPH 0.33.0, with the gray samples OpenJPEG decodes.
    private static readonly (string Name, int Width, int Height, byte[] File, byte[] Samples)[] Files =
    [
        (
            "reversible",
            5,
            3,
            Convert.FromHexString(
                "FF4FFF510029000000000005000000030000000000000000000000050000000300000000000000000001070101FF52000C00"
                    + "000001000104040001FF5C00074040484850FF64000D00016461726B7261697365FF90000A00000000002F0001FF93DF8040"
                    + "08FC33CA42E85A03CFC01A3ED0483EA0300C17A8BFB3EF0B25244708268FFFD9"
            ),
            [0, 11, 17, 26, 32, 8, 17, 241, 32, 17, 7, 14, 242, 33, 44]
        ),
        (
            "irreversible",
            3,
            5,
            Convert.FromHexString(
                "FF4FFF510029000000000003000000050000000000000000000000030000000500000000000000000001070101FF52000C00"
                    + "000001000104040000FF5C000B42482457D357D35762FF64000D00016461726B7261697365FF90000A0000000000310001FF"
                    + "93DF98480789C79E5A3BE3624FC7E00D0FB4161F68180B277962BBBF0E9693878F05A303FFD9"
            ),
            [0, 8, 13, 9, 14, 17, 17, 240, 14, 11, 239, 34, 20, 25, 27]
        ),
        (
            "high throughput",
            3,
            5,
            Convert.FromHexString(
                "FF4FFF510029400000000003000000050000000000000000000000030000000500000000000000000001070101FF50000800"
                    + "0200000022FF52000C00020001000504044000FF5C002322771876EA76EA76BC6F006F006EE2674C674C6764500350035046"
                    + "57D257D25761FF64001700014F70656E4A50482056657220302E33332E302EFF90000A0000000000540001FF93C001282503"
                    + "0774000000C004A0DC01877400C0134012C01200B8FB000B74007001877400FC277300C01530054401304730450087F18B76"
                    + "003F7ECEFE0041B4007D80010B7400FFD9"
            ),
            [0, 12, 12, 0, 16, 22, 8, 240, 27, 10, 238, 21, 14, 18, 30]
        ),
    ];

    internal static void Register(List<Check> checks)
    {
        checks.Add(new(Module, "JPEG 2000 decodes both wavelets and both block coders", Decode));
        checks.Add(new(Module, "JPEG 2000 keeps a JP2 file's alpha, metadata and lossless samples", RoundTrip));
        checks.Add(new(Module, "JPEG 2000 writes the same lossy bytes, and decodes them halved and in part", Lossy));
    }

    private static void Decode(CheckContext context)
    {
        foreach ((string name, int width, int height, byte[] file, byte[] samples) in Files)
        {
            using PixelBuffer picture = Decoded(file, new DecodeRequest(), out ImageInfo info);
            context.Require(info.Warnings.Count == 0, $"{name}: a warning, {info.Warnings.Count}");
            context.Require(
                (picture.Width, picture.Height, picture.Format) == (width, height, PixelFormat.Gray8),
                $"{name}: {picture.Width}x{picture.Height} {picture.Format}"
            );
            for (int y = 0; y < height; y++)
            {
                context.Require(
                    picture.GetRow(0, y)[..width].SequenceEqual(samples.AsSpan(y * width, width)),
                    $"{name}: row {y} differs from OpenJPEG's"
                );
            }
        }
    }

    private static void RoundTrip(CheckContext context)
    {
        using PixelBuffer picture = Picture(70, 37, PixelFormat.Rgba16);
        picture.Orientation = 6;
        byte[] xmp = [.. "<x:xmpmeta/>"u8];
        var options = new Jpeg2000EncoderOptions { TileSize = 64, Metadata = new ImageMetadata(Xmp: xmp) };

        using PixelBuffer back = Decoded(Encoded(picture, options), new DecodeRequest(), out ImageInfo info);

        context.Require(info.PixelFormat == PixelFormat.Rgba16, $"format {info.PixelFormat}, not Rgba16");
        context.Require(info.Orientation == 6, $"orientation {info.Orientation}, not 6");
        context.Require(info.Xmp.AsSpan().SequenceEqual(xmp), "the XMP packet did not come back");
        for (int y = 0; y < picture.Height; y++)
            context.Require(Row(picture, y).SequenceEqual(Row(back, y)), $"row {y} did not round-trip");
    }

    private static void Lossy(CheckContext context)
    {
        using PixelBuffer picture = Picture(128, 96, PixelFormat.Rgb8);
        byte[] file = Encoded(picture, new Jpeg2000EncoderOptions { CompressionRatios = [20, 8] });
        string hash = Convert.ToHexStringLower(SHA256.HashData(file));
        context.Require(hash == "65c2960eab1e90d88cee32c2547a7f17deedcf8db4f3669187a78153103388c7", $"the file's hash is {hash}");

        using PixelBuffer whole = Decoded(file, new DecodeRequest(), out _);
        using PixelBuffer half = Decoded(file, new DecodeRequest { TargetSize = new SizeI(64, 48) }, out _);
        context.Require((half.Width, half.Height) == (64, 48), $"the halved picture is {half.Width}x{half.Height}");
        var region = new RectI(33, 21, 50, 40);
        using PixelBuffer part = Decoded(file, new DecodeRequest { Region = region }, out _);
        for (int y = 0; y < region.Height; y++)
        {
            context.Require(
                Row(part, y).SequenceEqual(Row(whole, region.Y + y).Slice(region.X * 3, region.Width * 3)),
                $"row {y} of the region differs from the whole picture's"
            );
        }
    }

    private static ReadOnlySpan<byte> Row(PixelBuffer picture, int y) =>
        picture.GetRow(0, y)[..(picture.Width * picture.Format.BytesPerPixel(0))];

    private static PixelBuffer Picture(int width, int height, PixelFormat format)
    {
        PixelBuffer picture = PixelBuffer.Allocate(width, height, format);
        int pixel = format.BytesPerPixel(0);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            for (int i = 0; i < width * pixel; i++)
                row[i] = (byte)((i / pixel * (3 + (i % pixel))) + (y * 5) + ((i / 40 + y / 9) % 2 * 60));
        }
        return picture;
    }

    private static byte[] Encoded(PixelBuffer picture, Jpeg2000EncoderOptions options)
    {
        using var output = new MemoryStream();
        new Jpeg2000Codec().Encode([new EncodeFrame(picture)], output, options, CancellationToken.None);
        return output.ToArray();
    }

    private static PixelBuffer Decoded(byte[] file, DecodeRequest request, out ImageInfo info)
    {
        using var sink = new BufferSink();
        using (IByteSource source = ByteSource.FromMemory(file))
            info = new Jpeg2000Codec().Decode(source, request, sink, CancellationToken.None);
        return sink.TakeBuffer();
    }
}
