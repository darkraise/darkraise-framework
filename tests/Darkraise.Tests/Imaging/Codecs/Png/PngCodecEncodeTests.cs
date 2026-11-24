using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using SizeI = Darkraise.Imaging.Primitives.SizeI;
using TileFormat = Darkraise.Imaging.Primitives.TileFormat;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class PngCodecEncodeTests
{
    private const int W = 31;
    private const int H = 17;

    private static readonly PngCodec Codec = new();

    public static TheoryData<string> Formats() => ["Rgba8", "Rgba16", "Bgra8", "Bgra16"];

    [Theory]
    [MemberData(nameof(Formats))]
    public void Encode_ThenDecode_RoundTripsBitExactly(string name)
    {
        PixelFormat format = Parse(name);
        using PixelBuffer input = Filled(format);

        byte[] png = Encode(new EncodeFrame(input));
        using var sink = new BufferSink();
        Codec.Decode(ByteSource.FromMemory(png), new DecodeRequest(), sink, CancellationToken.None);
        using PixelBuffer decoded = sink.TakeBuffer();

        int stride = format.MinStride(0, W);
        byte[] back = new byte[stride * H];
        PixelConverter.ConvertRows(decoded.Format, decoded.GetPlane(0).Span, decoded.GetStride(0), format, back, stride, W, H);
        Assert.Equal(input.GetPlane(0).Span[..(stride * H)].ToArray(), back);
    }

    [Fact]
    public void Encode_IsDeterministicAndCarriesNoAncillaryChunks()
    {
        using PixelBuffer input = Filled(PixelFormat.Bgra8);
        var options = new PngEncoderOptions { Metadata = new ImageMetadata(IccProfile: [1, 2, 3], Exif: [4, 5], Xmp: [6]) };

        byte[] first = Encode(new EncodeFrame(input), options);
        byte[] second = Encode(new EncodeFrame(input), options);

        Assert.Equal(first, second);
        Assert.Equal(["IHDR", "IDAT", "IEND"], PngFixture.ChunkTypes(first));
        byte[] today = PngEncoder.Encode(input.GetPlane(0).Span, new SizeI(W, H), TileFormat.Bgra8);
        Assert.Equal(today, first);
        Assert.Equal("F73FD68132E81B820D841254EB343A78E3FE9E27CF226BBB206E5A229A29E076", Convert.ToHexString(SHA256.HashData(first)));
    }

    [Fact]
    public void Encode_RefusesOtherFormatsAndSecondFrames()
    {
        using PixelBuffer rgb = PixelBuffer.Allocate(W, H, PixelFormat.Rgb8);
        using PixelBuffer bgra = Filled(PixelFormat.Bgra8);

        var refused = Assert.Throws<ArgumentException>(() => Encode(new EncodeFrame(rgb)));
        Assert.Contains("Rgba8, Rgba16, Bgra8, Bgra16", refused.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() =>
            Codec.Encode([new EncodeFrame(bgra), new EncodeFrame(bgra)], new MemoryStream(), new PngEncoderOptions(), CancellationToken.None)
        );
    }

    private static byte[] Encode(EncodeFrame frame, EncoderOptions? options = null)
    {
        using var output = new MemoryStream();
        Codec.Encode([frame], output, options ?? new PngEncoderOptions(), CancellationToken.None);
        return output.ToArray();
    }

    private static PixelFormat Parse(string name) =>
        name switch
        {
            "Rgba8" => PixelFormat.Rgba8,
            "Rgba16" => PixelFormat.Rgba16,
            "Bgra8" => PixelFormat.Bgra8,
            _ => PixelFormat.Bgra16,
        };

    // Random samples, with the alpha channel cycling through every value of its depth.
    private static PixelBuffer Filled(PixelFormat format)
    {
        var buffer = PixelBuffer.Allocate(W, H, format);
        var random = new Random(31 * 17);
        bool wide = format.SampleType == SampleType.UInt16;
        int sampleBytes = wide ? 2 : 1;
        int alphaOffset = 3 * sampleBytes;
        int pixel = 0;
        for (int y = 0; y < H; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            random.NextBytes(row);
            for (int x = 0; x < W; x++, pixel++)
            {
                Span<byte> alpha = row.Slice((x * 4 * sampleBytes) + alphaOffset, sampleBytes);
                if (wide)
                    BitConverter.TryWriteBytes(alpha, (ushort)(pixel * 257 % 65536));
                else
                    alpha[0] = (byte)pixel;
            }
        }
        return buffer;
    }
}
