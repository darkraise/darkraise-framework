using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class PngAutoFormTests
{
    private const int Width = 13;
    private const int Height = 7;

    private static readonly PngCodec Codec = new();

    private static readonly PixelFormat[] InputFormats =
    [
        PixelFormat.Gray8,
        PixelFormat.Gray16,
        PixelFormat.GrayAlpha8,
        PixelFormat.GrayAlpha16,
        PixelFormat.Rgb8,
        PixelFormat.Rgb16,
        PixelFormat.Rgba8,
        PixelFormat.Rgba16,
        PixelFormat.Bgra8,
        PixelFormat.Bgra16,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> SpecRows => ["three-colours", "gray16-on-257", "gray-0-255", "key-over-256", "opaque-300"];

    // A11: each image's smallest lossless form, read back from IHDR and tRNS.
    [Theory]
    [MemberData(nameof(SpecRows))]
    public void DefaultOptions_PickSpecForm(string row)
    {
        var (format, width, rgba, type, depth, key) = Spec(row);

        byte[] file = Encode(PngForcedFormTests.Pack(rgba, format), width, rgba.Length / 4 / width, format, new());

        Assert.Equal((byte)depth, file[24]);
        Assert.Equal((byte)type, file[25]);
        byte[]? trns = PngForcedFormTests.Chunks(file).Where(c => c.Type == "tRNS").Select(c => c.Data).SingleOrDefault();
        Assert.Equal(key, trns);
    }

    // Gray comes before palette at equal bits; fewer bits beat the tie order.
    [Theory]
    [InlineData(new[] { 0, 85, 170, 255 }, PngColorType.Gray, 2)]
    [InlineData(new[] { 1, 2, 3, 4 }, PngColorType.Palette, 2)]
    public void Ties_FollowOrder(int[] levels, PngColorType type, int depth)
    {
        var rgba = new ushort[Width * Height * 4];
        for (int p = 0; p < Width * Height; p++)
        {
            rgba[p * 4] = rgba[(p * 4) + 1] = rgba[(p * 4) + 2] = (ushort)levels[p % levels.Length];
            rgba[(p * 4) + 3] = 255;
        }

        byte[] file = Encode(PngForcedFormTests.Pack(rgba, PixelFormat.Rgba8), Width, Height, PixelFormat.Rgba8, new());

        Assert.Equal((byte)depth, file[24]);
        Assert.Equal((byte)type, file[25]);
    }

    public static TheoryData<string, bool, bool> RoundTripRows
    {
        get
        {
            var rows = new TheoryData<string, bool, bool>();
            foreach (PixelFormat format in InputFormats)
            foreach (bool interlace in new[] { false, true })
            foreach (bool few in new[] { false, true })
                rows.Add(format.ToString(), interlace, few);
            return rows;
        }
    }

    // A13, automatic half: the encode decodes back to the input and writes the form the analysis chooses.
    [Theory]
    [MemberData(nameof(RoundTripRows))]
    public void Auto_RoundTrips(string formatName, bool interlace, bool few)
    {
        PixelFormat format = InputFormats.Single(f => f.ToString() == formatName);
        byte[] pixels = PngForcedFormTests.Pack(PngForcedFormTests.Fit(few ? Few(format) : Varied(format), format), format);

        byte[] file = Encode(pixels, Width, Height, format, new PngEncoderOptions { Interlace = interlace });

        using var buffer = PixelBuffer.Wrap(pixels, Width, Height, format, format.MinStride(0, Width));
        PngForm chosen = PngFormAnalysis.Gather([buffer], null, null, Ct).Choose();
        Assert.Equal((byte)chosen.BitDepth, file[24]);
        Assert.Equal((byte)chosen.ColorType, file[25]);
        Assert.Equal(interlace ? (byte)1 : (byte)0, file[28]);
        var sink = new MemoryPixelSink();
        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new ConvertingSink(sink, format), Ct);
        Assert.Equal(format, sink.Header!.Format);
        Assert.Equal(pixels, sink.Pixels);
    }

    private static (PixelFormat Format, int Width, ushort[] Rgba, PngColorType Type, int Depth, byte[]? Key) Spec(string row)
    {
        switch (row)
        {
            case "three-colours":
                return (
                    PixelFormat.Rgba8,
                    Width,
                    Pixels(Width * Height, p => (p % 3 * 80, 200 - (p % 3 * 50), p % 3 * 30, 255)),
                    PngColorType.Palette,
                    2,
                    null
                );
            case "gray16-on-257":
                // 91 odd levels times 257: exact at 8 bits, not on the 4-bit grid.
                return (
                    PixelFormat.Gray16,
                    Width,
                    Pixels(
                        Width * Height,
                        p =>
                        {
                            int v = ((p * 2) + 1) * 257;
                            return (v, v, v, 65535);
                        }
                    ),
                    PngColorType.Gray,
                    8,
                    null
                );
            case "gray-0-255":
                return (
                    PixelFormat.Gray8,
                    Width,
                    Pixels(
                        Width * Height,
                        p =>
                        {
                            int v = p % 2 * 255;
                            return (v, v, v, 255);
                        }
                    ),
                    PngColorType.Gray,
                    1,
                    null
                );
            case "key-over-256":
                // 392 opaque colours and one transparent colour, which no opaque pixel shares.
                return (
                    PixelFormat.Rgba8,
                    20,
                    Pixels(400, p => p % 50 == 7 ? (1, 2, 3, 0) : (p & 255, p >> 8, 200, 255)),
                    PngColorType.Rgb,
                    8,
                    [0, 1, 0, 2, 0, 3]
                );
            default:
                return (PixelFormat.Rgba8, 20, Pixels(300, p => (p & 255, p >> 8, 200, 255)), PngColorType.Rgb, 8, null);
        }
    }

    private static ushort[] Pixels(int count, Func<int, (int R, int G, int B, int A)> pixel)
    {
        var rgba = new ushort[count * 4];
        for (int p = 0; p < count; p++)
        {
            var (r, g, b, a) = pixel(p);
            rgba[p * 4] = (ushort)r;
            rgba[(p * 4) + 1] = (ushort)g;
            rgba[(p * 4) + 2] = (ushort)b;
            rgba[(p * 4) + 3] = (ushort)a;
        }
        return rgba;
    }

    // Every sample hashed from its position, so no form below the input's own holds it.
    private static ushort[] Varied(PixelFormat format)
    {
        int depth = PngForcedFormTests.SampleDepth(format);
        var rgba = new ushort[Width * Height * 4];
        for (int i = 0; i < rgba.Length; i++)
            rgba[i] = (ushort)(((uint)(i + 1) * 2654435761u) >> (32 - depth));
        return rgba;
    }

    // Four colours, one of them transparent where the input has alpha.
    private static ushort[] Few(PixelFormat format)
    {
        int scale = PngForcedFormTests.SampleDepth(format) == 16 ? 257 : 1;
        (int, int, int, int)[] colours = [(255, 0, 0, 255), (0, 255, 0, 255), (0, 0, 255, 255), (9, 9, 9, 0)];
        return Pixels(
            Width * Height,
            p =>
            {
                var (r, g, b, a) = colours[p % 4];
                return (r * scale, g * scale, b * scale, a * scale);
            }
        );
    }

    private static byte[] Encode(byte[] pixels, int width, int height, PixelFormat format, PngEncoderOptions options)
    {
        using var buffer = PixelBuffer.Wrap(pixels, width, height, format, format.MinStride(0, width));
        using var output = new MemoryStream();
        Codec.Encode([new EncodeFrame(buffer)], output, options, Ct);
        return output.ToArray();
    }
}
