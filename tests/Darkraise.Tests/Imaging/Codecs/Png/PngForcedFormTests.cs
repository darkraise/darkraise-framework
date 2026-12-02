using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Png;

public sealed class PngForcedFormTests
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

    // Every legal (colour type, depth), and the gray and RGB forms again with a tRNS key.
    private static readonly (PngColorType Type, int Depth, bool Key)[] Forms =
    [
        (PngColorType.Gray, 1, false),
        (PngColorType.Gray, 2, false),
        (PngColorType.Gray, 4, false),
        (PngColorType.Gray, 8, false),
        (PngColorType.Gray, 16, false),
        (PngColorType.Gray, 1, true),
        (PngColorType.Gray, 2, true),
        (PngColorType.Gray, 4, true),
        (PngColorType.Gray, 8, true),
        (PngColorType.Gray, 16, true),
        (PngColorType.Rgb, 8, false),
        (PngColorType.Rgb, 16, false),
        (PngColorType.Rgb, 8, true),
        (PngColorType.Rgb, 16, true),
        (PngColorType.Palette, 1, false),
        (PngColorType.Palette, 2, false),
        (PngColorType.Palette, 4, false),
        (PngColorType.Palette, 8, false),
        (PngColorType.GrayAlpha, 8, false),
        (PngColorType.GrayAlpha, 16, false),
        (PngColorType.Rgba, 8, false),
        (PngColorType.Rgba, 16, false),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, PngColorType, int, bool, bool> RoundTripRows
    {
        get
        {
            var rows = new TheoryData<string, PngColorType, int, bool, bool>();
            foreach (PixelFormat format in InputFormats)
            foreach (var (type, depth, key) in Forms)
            foreach (bool interlace in new[] { false, true })
            {
                // A keyed form marks transparent pixels, which an input without alpha cannot have.
                if (depth <= SampleDepth(format) && (!key || HasAlpha(format)))
                    rows.Add(format.ToString(), type, depth, key, interlace);
            }
            return rows;
        }
    }

    [Theory]
    [MemberData(nameof(RoundTripRows))]
    public void ForcedForm_RoundTrips(string formatName, PngColorType type, int depth, bool key, bool interlace)
    {
        PixelFormat format = InputFormats.Single(f => f.ToString() == formatName);
        byte[] pixels = Pack(Fit(Image(type, depth, key, SampleDepth(format)), format), format);

        byte[] file = Encode(
            pixels,
            format,
            new PngEncoderOptions
            {
                ColorType = type,
                BitDepth = depth,
                Interlace = interlace,
            }
        );

        Assert.Equal((byte)depth, file[24]);
        Assert.Equal((byte)type, file[25]);
        Assert.Equal(interlace ? (byte)1 : (byte)0, file[28]);
        // The palette image has entries of partial alpha; gray and RGB carry a key only when the image needs one.
        Assert.Equal(key || (type == PngColorType.Palette && HasAlpha(format)), Chunks(file).Any(c => c.Type == "tRNS"));
        var sink = new MemoryPixelSink();
        Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new ConvertingSink(sink, format), Ct);
        Assert.Equal(format, sink.Header!.Format);
        Assert.Equal(pixels, sink.Pixels);
    }

    public static TheoryData<string> ErrorRows =>
        new()
        {
            "Rgb 4",
            "Palette 16",
            "GrayAlpha 2",
            "Gray 16 from 8",
            "Rgb 16 from 8",
            "Palette 1 for 3 colours",
            "Gray for colour",
            "Rgb for partial alpha",
        };

    [Theory]
    [MemberData(nameof(ErrorRows))]
    public void ForcedOptionErrors(string row)
    {
        var (image, options) = row switch
        {
            "Rgb 4" => (OpaqueGray(), new PngEncoderOptions { ColorType = PngColorType.Rgb, BitDepth = 4 }),
            "Palette 16" => (OpaqueGray(), new PngEncoderOptions { ColorType = PngColorType.Palette, BitDepth = 16 }),
            "GrayAlpha 2" => (OpaqueGray(), new PngEncoderOptions { ColorType = PngColorType.GrayAlpha, BitDepth = 2 }),
            "Gray 16 from 8" => (OpaqueGray(), new PngEncoderOptions { ColorType = PngColorType.Gray, BitDepth = 16 }),
            "Rgb 16 from 8" => (OpaqueGray(), new PngEncoderOptions { ColorType = PngColorType.Rgb, BitDepth = 16 }),
            "Palette 1 for 3 colours" => (
                Colours(3, alpha: 255),
                new PngEncoderOptions { ColorType = PngColorType.Palette, BitDepth = 1 }
            ),
            "Gray for colour" => (Colours(3, alpha: 255), new PngEncoderOptions { ColorType = PngColorType.Gray }),
            "Rgb for partial alpha" => (Colours(3, alpha: 128), new PngEncoderOptions { ColorType = PngColorType.Rgb }),
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };

        string message = AssertRefused(image, PixelFormat.Rgba8, options);

        Assert.NotEqual(AssertRefused(new byte[Width * Height * 4], PixelFormat.Cmyk8, new PngEncoderOptions()), message);
    }

    [Fact]
    public void ForcedOptionErrors_Cmyk8Frame_IsRefused() =>
        AssertRefused(new byte[Width * Height * 4], PixelFormat.Cmyk8, new PngEncoderOptions());

    [Fact]
    public void ForcedOptionErrors_NegativeLoopCount_ThrowsAtSet() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new PngEncoderOptions { LoopCount = -1 });

    [Theory]
    [InlineData(PngColorType.Gray, 1)]
    [InlineData(PngColorType.Gray, 2)]
    [InlineData(PngColorType.Gray, 4)]
    [InlineData(PngColorType.Palette, 1)]
    [InlineData(PngColorType.Palette, 2)]
    [InlineData(PngColorType.Palette, 4)]
    [InlineData(PngColorType.Palette, 8)]
    public void SubBytePaletteFilters_AreNone(PngColorType type, int depth)
    {
        byte[] pixels = Pack(Image(type, depth, key: false, 8), PixelFormat.Rgba8);

        byte[] file = Encode(pixels, PixelFormat.Rgba8, new PngEncoderOptions { ColorType = type, BitDepth = depth });

        byte[] raw = Inflate(file);
        int rowBytes = 1 + (((Width * depth) + 7) / 8);
        Assert.Equal(Height * rowBytes, raw.Length);
        for (int y = 0; y < Height; y++)
            Assert.Equal(0, raw[y * rowBytes]);
    }

    // Recorded from master before the encoder learned any form but RGBA; Task 15 drops this test when the default flips.
    [Theory]
    [InlineData(false, "88466021921eea8902122f218aa1d15dff6409286c4f1c5361135cad946cfcba")]
    [InlineData(true, "21817a2abda5c8b5acc8a06f156986415a5ef8728da54307988172216d4f3a40")]
    public void NullOptions_WriteTodaysBytes(bool wide, string sha256)
    {
        PixelFormat format = wide ? PixelFormat.Rgba16 : PixelFormat.Rgba8;
        var pixels = new byte[23 * 11 * format.BytesPerPixel(0)];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)((i * 37) ^ (i >> 3));
        using var buffer = PixelBuffer.Wrap(pixels, 23, 11, format, format.MinStride(0, 23));
        using var output = new MemoryStream();

        Codec.Encode([new EncodeFrame(buffer)], output, new PngEncoderOptions(), Ct);

        string actual = Convert.ToHexStringLower(SHA256.HashData(output.ToArray()));
        Assert.True(sha256 == actual, actual);
    }

    private static int SampleDepth(PixelFormat format) => format.SampleType == SampleType.UInt16 ? 16 : 8;

    // The value of a depth-bit sample k widened to target bits by repeating its bits, as the decoder widens.
    private static ushort Replicate(int k, int depth, int target)
    {
        int value = 0;
        for (int filled = 0; filled < target; filled += depth)
            value = (value << depth) | k;
        return (ushort)(value >> (((target + depth - 1) / depth * depth) - target));
    }

    // Straight R, G, B, A per pixel at the input's sample depth, made to fit the form exactly.
    private static ushort[] Image(PngColorType type, int depth, bool key, int sampleDepth)
    {
        int levels = 1 << depth;
        ushort max = (ushort)((1 << sampleDepth) - 1);
        var px = new ushort[Width * Height * 4];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int p = (y * Width) + x;
            ushort Sample(int seed) => Replicate((seed & int.MaxValue) % levels, depth, sampleDepth);
            ushort r,
                g,
                b,
                a = max;
            switch (type)
            {
                case PngColorType.Gray:
                    r = g = b = key ? Replicate(1 + (p % (levels - 1)), depth, sampleDepth) : Sample((p * 5) + x);
                    break;
                case PngColorType.GrayAlpha:
                    r = g = b = Sample(p * 37);
                    a = Sample((p * 11) + 3);
                    break;
                case PngColorType.Palette:
                    int count = Math.Min(levels, 50);
                    int j = p % count;
                    r = Replicate(j, 8, sampleDepth);
                    g = Replicate(255 - (j * 3), 8, sampleDepth);
                    b = Replicate((j * 7) & 255, 8, sampleDepth);
                    a = j % 3 == 1 ? Replicate(128, 8, sampleDepth) : max;
                    break;
                default:
                    r = key ? Replicate(1 + (p % (levels - 1)), depth, sampleDepth) : Sample(p * 2731);
                    g = Sample((p * 59) + 7);
                    b = Sample(p * 1013);
                    if (type == PngColorType.Rgba)
                        a = Sample((p * 13) + 1);
                    break;
            }
            if (key && (x + y) % 4 == 0)
                (r, g, b, a) = (0, 0, 0, 0);
            px[p * 4] = r;
            px[(p * 4) + 1] = g;
            px[(p * 4) + 2] = b;
            px[(p * 4) + 3] = a;
        }
        return px;
    }

    private static bool HasAlpha(PixelFormat format) => format.ChannelCount is 2 or 4;

    // An image made for a form, narrowed to what the input holds: gray inputs get gray pixels, inputs without alpha
    // opaque ones. Neither change takes the image out of its form: palette colours stay distinct by their red sample.
    private static ushort[] Fit(ushort[] rgba, PixelFormat format)
    {
        ushort max = (ushort)((1 << SampleDepth(format)) - 1);
        for (int p = 0; p < rgba.Length; p += 4)
        {
            if (format.ChannelCount <= 2)
                rgba[p + 1] = rgba[p + 2] = rgba[p];
            if (!HasAlpha(format))
                rgba[p + 3] = max;
        }
        return rgba;
    }

    // R, G, B, A per pixel into the input's own channels, in host order.
    private static byte[] Pack(ushort[] rgba, PixelFormat format)
    {
        int[] channels = format.ChannelCount switch
        {
            1 => [0],
            2 => [0, 3],
            3 => [0, 1, 2],
            _ => format.ChannelOrder == ChannelOrder.Bgr ? [2, 1, 0, 3] : [0, 1, 2, 3],
        };
        bool wide = format.SampleType == SampleType.UInt16;
        int pixels = rgba.Length / 4;
        var bytes = new byte[pixels * channels.Length * (wide ? 2 : 1)];
        for (int p = 0; p < pixels; p++)
        for (int c = 0; c < channels.Length; c++)
        {
            ushort value = rgba[(p * 4) + channels[c]];
            int at = (p * channels.Length) + c;
            if (wide)
                BitConverter.TryWriteBytes(bytes.AsSpan(at * 2), value);
            else
                bytes[at] = (byte)value;
        }
        return bytes;
    }

    private static byte[] OpaqueGray()
    {
        var px = new byte[Width * Height * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            px[i] = px[i + 1] = px[i + 2] = (byte)(i * 3);
            px[i + 3] = 255;
        }
        return px;
    }

    private static byte[] Colours(int count, byte alpha)
    {
        var px = new byte[Width * Height * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            int j = i / 4 % count;
            px[i] = (byte)(j * 80);
            px[i + 1] = (byte)(200 - (j * 50));
            px[i + 2] = (byte)(j * 30);
            px[i + 3] = j == 0 ? alpha : (byte)255;
        }
        return px;
    }

    private static byte[] Encode(byte[] pixels, PixelFormat format, PngEncoderOptions options)
    {
        using var buffer = PixelBuffer.Wrap(pixels, Width, Height, format, format.MinStride(0, Width));
        using var output = new MemoryStream();
        Codec.Encode([new EncodeFrame(buffer)], output, options, Ct);
        return output.ToArray();
    }

    private static string AssertRefused(byte[] pixels, PixelFormat format, PngEncoderOptions options)
    {
        using var buffer = PixelBuffer.Wrap(pixels, Width, Height, format, format.MinStride(0, Width));
        using var output = new MemoryStream();
        var error = Assert.Throws<ArgumentException>(() => Codec.Encode([new EncodeFrame(buffer)], output, options, Ct));
        Assert.Equal(0, output.Length);
        return error.Message;
    }

    private static IEnumerable<(string Type, byte[] Data)> Chunks(byte[] file)
    {
        for (int at = 8; at < file.Length; )
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            string type = System.Text.Encoding.ASCII.GetString(file, at + 4, 4);
            yield return (type, file.AsSpan(at + 8, length).ToArray());
            at += 12 + length;
        }
    }

    private static byte[] Inflate(byte[] file)
    {
        byte[] data = [.. Chunks(file).Where(c => c.Type == "IDAT").SelectMany(c => c.Data)];
        using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zlib.CopyTo(raw);
        return raw.ToArray();
    }
}
