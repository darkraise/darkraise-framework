using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Pixels;

public sealed class PixelConverterTests
{
    private const int Width = 3;
    private const int Height = 2;
    private const int Padding = 4;
    private const byte Untouched = 0xCD;

    private static readonly int[] Samples8 = [0, 1, 127, 128, 254, 255];
    private static readonly int[] Samples16 = [0, 1, 32767, 32768, 65534, 65535];

    private static readonly Dictionary<string, PixelFormat> Formats = new()
    {
        ["Gray8"] = PixelFormat.Gray8,
        ["Gray16"] = PixelFormat.Gray16,
        ["GrayAlpha8"] = PixelFormat.GrayAlpha8,
        ["GrayAlpha16"] = PixelFormat.GrayAlpha16,
        ["Rgb8"] = PixelFormat.Rgb8,
        ["Rgb16"] = PixelFormat.Rgb16,
        ["Rgba8"] = PixelFormat.Rgba8,
        ["Rgba16"] = PixelFormat.Rgba16,
        ["Bgra8"] = PixelFormat.Bgra8,
        ["Bgra16"] = PixelFormat.Bgra16,
    };

    public static TheoryData<string, string> SupportedPairs()
    {
        var data = new TheoryData<string, string>();
        foreach (string source in Formats.Keys)
        {
            foreach (string target in new[] { "Bgra8", "Bgra16", "Rgba8", "Rgba16" })
            {
                data.Add(source, target);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SupportedPairs))]
    public void SupportedPairs_ConvertBitExactly(string sourceName, string targetName)
    {
        PixelFormat from = Formats[sourceName];
        PixelFormat to = Formats[targetName];
        bool source16 = from.SampleType == SampleType.UInt16;
        bool target16 = to.SampleType == SampleType.UInt16;
        int[] samples = source16 ? Samples16 : Samples8;
        int channels = from.ChannelCount;
        int sourceStride = from.MinStride(0, Width) + Padding;
        int destinationStride = to.MinStride(0, Width) + Padding;
        byte[] source = new byte[sourceStride * Height];
        byte[] destination = new byte[destinationStride * Height];
        Array.Fill(destination, Untouched);

        // Every channel of every pixel holds a different sample, so a swapped channel cannot go unseen.
        int Value(int pixel, int channel) => samples[(pixel + channel) % samples.Length];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                for (int c = 0; c < channels; c++)
                {
                    WriteSample(
                        source,
                        (y * sourceStride) + (((x * channels) + c) * (source16 ? 2 : 1)),
                        Value((y * Width) + x, c),
                        source16
                    );
                }
            }
        }

        Assert.True(PixelConverter.CanConvert(from, to));
        PixelConverter.ConvertRows(from, source, sourceStride, to, destination, destinationStride, Width, Height);

        int max = source16 ? 65535 : 255;
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int pixel = (y * Width) + x;
                (int r, int g, int b, int a) = sourceName switch
                {
                    "Gray8" or "Gray16" => (Value(pixel, 0), Value(pixel, 0), Value(pixel, 0), max),
                    "GrayAlpha8" or "GrayAlpha16" => (Value(pixel, 0), Value(pixel, 0), Value(pixel, 0), Value(pixel, 1)),
                    "Rgb8" or "Rgb16" => (Value(pixel, 0), Value(pixel, 1), Value(pixel, 2), max),
                    "Rgba8" or "Rgba16" => (Value(pixel, 0), Value(pixel, 1), Value(pixel, 2), Value(pixel, 3)),
                    _ => (Value(pixel, 2), Value(pixel, 1), Value(pixel, 0), Value(pixel, 3)),
                };
                int[] expected = targetName.StartsWith("Bgra", StringComparison.Ordinal)
                    ? new[] { b, g, r, a }
                    : new[] { r, g, b, a };
                for (int c = 0; c < 4; c++)
                {
                    int offset = (y * destinationStride) + (((x * 4) + c) * (target16 ? 2 : 1));
                    Assert.Equal(Scale(expected[c], source16, target16), ReadSample(destination, offset, target16));
                }
            }

            for (int p = to.MinStride(0, Width); p < destinationStride; p++)
            {
                Assert.Equal(Untouched, destination[(y * destinationStride) + p]);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void UnsupportedPairs_ThrowNamingBothFormats(int pair)
    {
        var premultipliedRgba8 = new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Rgb);
        var premultipliedBgra8 = new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Bgr);
        (PixelFormat from, PixelFormat to) = pair switch
        {
            0 => (PixelFormat.Rgba8, PixelFormat.Gray8),
            1 => (PixelFormat.Bgra8, PixelFormat.GrayAlpha8),
            2 => (premultipliedRgba8, PixelFormat.Bgra8),
            3 => (PixelFormat.Bgra8, premultipliedBgra8),
            4 => (PixelFormat.Cmyk8, PixelFormat.Bgra8),
            5 => (PixelFormat.YCbCr420Planar8, PixelFormat.Rgba8),
            _ => (PixelFormat.Rgba8, PixelFormat.RgbaFloat),
        };

        Assert.False(PixelConverter.CanConvert(from, to));
        var error = Assert.Throws<NotSupportedException>(() =>
            PixelConverter.ConvertRows(from, new byte[64], 16, to, new byte[64], 16, 1, 1)
        );
        Assert.Contains(from.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Contains(to.ToString(), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SampleDepth_ScalesLowBitGray()
    {
        Assert.Equal(255, SampleDepth.ScaleToByte(1, 1));
        Assert.Equal(170, SampleDepth.ScaleToByte(2, 2));
        Assert.Equal(153, SampleDepth.ScaleToByte(9, 4));
        Assert.Equal(128, SampleDepth.Reduce16To8(32896));
        Assert.Equal(65535, SampleDepth.Expand8To16(255));
    }

    private static int Scale(int value, bool source16, bool target16) =>
        (source16, target16) switch
        {
            (false, true) => value * 257,
            (true, false) => ((value * 255) + 32767) / 65535,
            _ => value,
        };

    private static void WriteSample(byte[] buffer, int offset, int value, bool wide)
    {
        if (wide)
        {
            ushort sample = (ushort)value;
            MemoryMarshal.Write(buffer.AsSpan(offset, 2), in sample);
        }
        else
        {
            buffer[offset] = (byte)value;
        }
    }

    private static int ReadSample(byte[] buffer, int offset, bool wide) =>
        wide ? MemoryMarshal.Read<ushort>(buffer.AsSpan(offset, 2)) : buffer[offset];
}
