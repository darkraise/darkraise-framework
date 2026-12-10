using System.Runtime.InteropServices;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class ColorTransformFormatTests
{
    private const int Pixels = 16;

    private static readonly ColorProfile Gray = ColorProfile.Parse(IccProfileBuilder.Gray(2.2).Build());
    private static readonly ColorProfile Cmyk = ColorProfile.Parse(IccProfileBuilder.CmykTable(withB2A: true).Build());
    private static readonly ColorProfile Lab = ColorProfile.Parse(IccProfileBuilder.Lab(4).Build());
    private static readonly ColorProfile Xyz = ColorProfile.Parse(IccProfileBuilder.Xyz().Build());
    private static readonly ColorProfile RgbTable = ColorProfile.Parse(IccProfileBuilder.RgbTable(2).Build());

    private static readonly PixelFormat Argb8 = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Straight, ChannelOrder.Rgb, true);
    private static readonly PixelFormat Rgba8P = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Rgb);
    private static readonly PixelFormat RgbFloat = new(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb);
    private static readonly PixelFormat RgbaFloatP = new(
        ColorModel.Rgb,
        SampleType.Float32,
        AlphaMode.Premultiplied,
        ChannelOrder.Rgb
    );
    private static readonly PixelFormat Lab8 = new(ColorModel.Lab, SampleType.UInt8);
    private static readonly PixelFormat Lab16 = new(ColorModel.Lab, SampleType.UInt16);
    private static readonly PixelFormat LabFloat = new(ColorModel.Lab, SampleType.Float32);

    private static readonly Dictionary<string, PixelFormat> ByName = AllFormats().ToDictionary(format => format.ToString());

    public static TheoryData<string> Formats()
    {
        var data = new TheoryData<string>();
        foreach (PixelFormat format in AllFormats())
            data.Add(format.ToString());
        return data;
    }

    // Sixteen neutral sRGB pixels, half of them half transparent, are written in the format and read back: the
    // format is a target, then a source, and a wrong channel, encoding or alpha rule moves a value by far more than
    // the bound.
    [Theory]
    [MemberData(nameof(Formats))]
    public void Every_interleaved_format_is_accepted(string name)
    {
        PixelFormat format = ByName[name];
        ColorProfile profile = format.ColorModel switch
        {
            ColorModel.Gray => Gray,
            ColorModel.Cmyk => Cmyk,
            ColorModel.Lab => Lab,
            _ => ColorProfile.SRgb,
        };
        bool bytes = format.SampleType == SampleType.UInt8;
        PixelFormat reference = bytes ? PixelFormat.Rgba8 : PixelFormat.Rgba16;
        var levels = new ushort[Pixels * 4];
        for (int i = 0; i < Pixels; i++)
        {
            levels.AsSpan(i * 4, 3).Fill((ushort)(i * 17 * 257));
            levels[(i * 4) + 3] = i % 2 == 0 ? ushort.MaxValue : (ushort)(128 * 257);
        }
        byte[] pixels = bytes
            ? Array.ConvertAll(levels, level => (byte)(level / 257))
            : MemoryMarshal.AsBytes<ushort>(levels).ToArray();

        byte[] stored = Convert(ColorProfile.SRgb, reference, profile, format, pixels, Pixels);
        Assert.Equal(Pixels * format.BytesPerPixel(0), stored.Length);
        byte[] back = Convert(profile, format, ColorProfile.SRgb, reference, stored, Pixels);

        int worst = 0;
        for (int i = 0; i < levels.Length; i++)
        {
            int level = bytes ? back[i] * 257 : MemoryMarshal.Cast<byte, ushort>(back)[i];
            if (i % 4 != 3)
                worst = Math.Max(worst, Math.Abs(level - levels[i]));
            else
                Assert.Equal(format.AlphaMode == AlphaMode.None ? ushort.MaxValue : levels[i], level);
        }
        Assert.True(worst <= Bound(format), $"{name}: a colour sample came back {worst} sixteen-bit levels away");
    }

    [Fact]
    public void Channel_order_is_honoured()
    {
        byte[] rgba = [10, 20, 30, 40];
        Assert.Equal(
            [30, 20, 10, 40],
            Convert(ColorProfile.SRgb, PixelFormat.Rgba8, ColorProfile.SRgb, PixelFormat.Bgra8, rgba, 1)
        );
        Assert.Equal([40, 10, 20, 30], Convert(ColorProfile.SRgb, PixelFormat.Rgba8, ColorProfile.SRgb, Argb8, rgba, 1));
        Assert.Equal([20, 30, 40, 10], Convert(ColorProfile.SRgb, Argb8, ColorProfile.SRgb, PixelFormat.Rgba8, rgba, 1));

        // Through a table profile, where the fast path reads and writes the same layouts.
        byte[] straight = Convert(RgbTable, PixelFormat.Rgba8, ColorProfile.SRgb, PixelFormat.Rgba8, [200, 100, 50, 40], 1);
        Assert.Equal(
            [straight[2], straight[1], straight[0], straight[3]],
            Convert(RgbTable, Argb8, ColorProfile.SRgb, PixelFormat.Bgra8, [40, 200, 100, 50], 1)
        );
        Assert.NotEqual(straight[0], straight[2]);
    }

    [Fact]
    public void Lab_and_xyz_encodings()
    {
        float[] white = Floats(Convert(Lab, Lab8, Lab, LabFloat, [255, 128, 128], 1));
        Assert.Equal(100f, white[0], 1e-3f);
        Assert.Equal(0f, white[1], 1e-3f);
        Assert.Equal(0f, white[2], 1e-3f);
        white = Floats(Convert(Lab, Lab16, Lab, LabFloat, Words(65535, 32896, 32896), 1));
        Assert.Equal(100f, white[0], 1e-3f);
        Assert.Equal(0f, white[1], 1e-3f);
        Assert.Equal(0f, white[2], 1e-3f);

        // The other way: L = v·100/max, and a and b are v − 128 at 8 bits and v/257 − 128 at 16.
        byte[] colour = MemoryMarshal.AsBytes<float>([40f, 20f, -30f]).ToArray();
        Assert.Equal([102, 148, 98], Convert(Lab, LabFloat, Lab, Lab8, colour, 1));
        ReadOnlySpan<ushort> words = MemoryMarshal.Cast<byte, ushort>(Convert(Lab, LabFloat, Lab, Lab16, colour, 1));
        Assert.InRange(words[0], 26213, 26215);
        Assert.InRange(words[1], 38035, 38037);
        Assert.InRange(words[2], 25185, 25187);

        // XYZ at 16 bits is ICC u1Fixed15: 32768 is 1.0.
        float[] xyz = Floats(Convert(Xyz, PixelFormat.Rgb16, Xyz, RgbFloat, Words(32768, 16384, 8192), 1));
        Assert.Equal(1f, xyz[0], 1e-3f);
        Assert.Equal(0.5f, xyz[1], 1e-3f);
        Assert.Equal(0.25f, xyz[2], 1e-3f);
        Assert.Throws<NotSupportedException>(() =>
            ColorTransform.Create(Xyz, PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.Rgb8)
        );
    }

    [Fact]
    public void Alpha_is_carried()
    {
        // Straight alpha is copied with its depth scaled, on each path.
        byte[] wide = Convert(ColorProfile.SRgb, PixelFormat.Rgba8, ColorProfile.SRgb, PixelFormat.Rgba16, [10, 20, 30, 128], 1);
        Assert.Equal(32896, MemoryMarshal.Cast<byte, ushort>(wide)[3]);
        wide = Convert(Gray, PixelFormat.GrayAlpha8, ColorProfile.SRgb, PixelFormat.Rgba16, [90, 128], 1);
        Assert.Equal(32896, MemoryMarshal.Cast<byte, ushort>(wide)[3]);
        byte[] narrow = Convert(Gray, PixelFormat.GrayAlpha16, ColorProfile.SRgb, PixelFormat.Rgba8, Words(23130, 32896), 1);
        Assert.Equal(128, narrow[3]);
        Assert.Equal(128, Convert(RgbTable, PixelFormat.Rgba8, ColorProfile.SRgb, PixelFormat.Bgra8, [10, 20, 30, 128], 1)[3]);

        // A premultiplied source is divided by its alpha before the conversion and multiplied after it.
        Assert.Equal(
            [120, 60, 20, 128],
            Convert(ColorProfile.SRgb, Rgba8P, ColorProfile.SRgb, PixelFormat.Rgba8, [60, 30, 10, 128], 1)
        );
        Assert.Equal(
            [60, 30, 10, 128],
            Convert(ColorProfile.SRgb, PixelFormat.Rgba8, ColorProfile.SRgb, Rgba8P, [120, 60, 20, 128], 1)
        );
        Assert.Equal([60, 30, 10, 128], Convert(ColorProfile.SRgb, Rgba8P, ColorProfile.SRgb, Rgba8P, [60, 30, 10, 128], 1));

        float[] colour = [0.8f, 0.4f, 0.2f, 0.5f];
        float[] premultiplied = [0.4f, 0.2f, 0.1f, 0.5f];
        float[] straight = Floats(
            Convert(
                ColorProfile.SRgb,
                PixelFormat.RgbaFloat,
                ColorProfile.AdobeRgbCompatible,
                PixelFormat.RgbaFloat,
                Bytes(colour),
                1
            )
        );
        float[] carried = Floats(
            Convert(ColorProfile.SRgb, RgbaFloatP, ColorProfile.AdobeRgbCompatible, RgbaFloatP, Bytes(premultiplied), 1)
        );
        Assert.NotEqual(colour[0], straight[0], 1e-2f);
        for (int channel = 0; channel < 3; channel++)
            Assert.Equal(straight[channel] * 0.5f, carried[channel], 1e-5f);
        Assert.Equal(0.5f, carried[3]);

        byte[] table = Convert(RgbTable, PixelFormat.Rgba8, ColorProfile.SRgb, PixelFormat.Rgba8, [120, 60, 20, 128], 1);
        byte[] tablePremultiplied = Convert(RgbTable, Rgba8P, ColorProfile.SRgb, Rgba8P, [60, 30, 10, 128], 1);
        for (int channel = 0; channel < 3; channel++)
            Assert.InRange(tablePremultiplied[channel], (table[channel] * 128 / 255.0) - 1, (table[channel] * 128 / 255.0) + 1);
        Assert.Equal(128, tablePremultiplied[3]);

        // A pixel of alpha 0 has colour 0, whatever its stored colour was.
        Assert.Equal([0, 0, 0, 0], Convert(ColorProfile.SRgb, Rgba8P, ColorProfile.SRgb, Rgba8P, [9, 9, 9, 0], 1));
        Assert.Equal([0, 0, 0, 0], Convert(ColorProfile.SRgb, Rgba8P, ColorProfile.SRgb, PixelFormat.Rgba8, [9, 9, 9, 0], 1));
        Assert.Equal([0, 0, 0, 0], Convert(RgbTable, Rgba8P, ColorProfile.SRgb, Rgba8P, [9, 9, 9, 0], 1));
        Assert.Equal(
            new float[4],
            Floats(
                Convert(
                    ColorProfile.SRgb,
                    RgbaFloatP,
                    ColorProfile.AdobeRgbCompatible,
                    RgbaFloatP,
                    Bytes([0.3f, 0.2f, 0.1f, 0f]),
                    1
                )
            )
        );

        // A target without alpha drops it, and the colour is the straight one.
        Assert.Equal(
            [120, 60, 20],
            Convert(ColorProfile.SRgb, Rgba8P, ColorProfile.SRgb, PixelFormat.Rgb8, [60, 30, 10, 128], 1)
        );
        Assert.Equal(
            [10, 20, 30],
            Convert(ColorProfile.SRgb, PixelFormat.Rgba8, ColorProfile.SRgb, PixelFormat.Rgb8, [10, 20, 30, 128], 1)
        );

        // A source without alpha gives the maximum.
        byte[] opaque = [10, 20, 30];
        Assert.Equal(255, Convert(ColorProfile.SRgb, PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.Rgba8, opaque, 1)[3]);
        Assert.Equal(255, Convert(RgbTable, PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.Rgba8, opaque, 1)[3]);
        byte[] words = Convert(ColorProfile.SRgb, PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.Rgba16, opaque, 1);
        Assert.Equal(65535, MemoryMarshal.Cast<byte, ushort>(words)[3]);
        Assert.Equal(
            1f,
            Floats(Convert(ColorProfile.SRgb, PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.RgbaFloat, opaque, 1))[3]
        );
        byte[] halves = Convert(ColorProfile.SRgb, PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.RgbaHalf, opaque, 1);
        Assert.Equal((Half)1f, MemoryMarshal.Cast<byte, Half>(halves)[3]);
    }

    [Fact]
    public void Inverted_cmyk_stores_the_complement()
    {
        var inverted8 = new PixelFormat(ColorModel.Cmyk, SampleType.UInt8, inverted: true);
        var inverted16 = new PixelFormat(ColorModel.Cmyk, SampleType.UInt16, inverted: true);
        var cmykFloat = new PixelFormat(ColorModel.Cmyk, SampleType.Float32);
        var invertedFloat = new PixelFormat(ColorModel.Cmyk, SampleType.Float32, inverted: true);
        byte[] inks = [0, 40, 80, 20, 200, 10, 0, 60];
        byte[] complement = Array.ConvertAll(inks, ink => (byte)(255 - ink));

        // As a source, at 8 bits (the fast table), 16 bits and float.
        byte[] plain = Convert(Cmyk, PixelFormat.Cmyk8, ColorProfile.SRgb, PixelFormat.Rgb8, inks, 2);
        Assert.Equal(plain, Convert(Cmyk, inverted8, ColorProfile.SRgb, PixelFormat.Rgb8, complement, 2));
        Assert.NotEqual(plain, Convert(Cmyk, PixelFormat.Cmyk8, ColorProfile.SRgb, PixelFormat.Rgb8, complement, 2));
        ushort[] wideInks = Array.ConvertAll(inks, ink => (ushort)(ink * 257));
        ushort[] wideComplement = Array.ConvertAll(wideInks, ink => (ushort)(65535 - ink));
        Assert.Equal(
            Convert(Cmyk, PixelFormat.Cmyk16, ColorProfile.SRgb, PixelFormat.Rgb16, Words(wideInks), 2),
            Convert(Cmyk, inverted16, ColorProfile.SRgb, PixelFormat.Rgb16, Words(wideComplement), 2)
        );
        float[] unitInks = Array.ConvertAll(inks, ink => ink / 255f);
        float[] unitComplement = Array.ConvertAll(unitInks, ink => 1f - ink);
        float[] fromPlain = Floats(Convert(Cmyk, cmykFloat, ColorProfile.SRgb, RgbFloat, Bytes(unitInks), 2));
        float[] fromInverted = Floats(Convert(Cmyk, invertedFloat, ColorProfile.SRgb, RgbFloat, Bytes(unitComplement), 2));
        for (int i = 0; i < fromPlain.Length; i++)
            Assert.Equal(fromPlain[i], fromInverted[i], 1e-5f);

        // As a target.
        byte[] rgb = [200, 120, 40, 30, 90, 160];
        byte[] target = Convert(ColorProfile.SRgb, PixelFormat.Rgb8, Cmyk, PixelFormat.Cmyk8, rgb, 2);
        Assert.Equal(
            Array.ConvertAll(target, ink => (byte)(255 - ink)),
            Convert(ColorProfile.SRgb, PixelFormat.Rgb8, Cmyk, inverted8, rgb, 2)
        );
        ushort[] wideRgb = Array.ConvertAll(rgb, value => (ushort)(value * 257));
        ReadOnlySpan<ushort> wideTarget = MemoryMarshal.Cast<byte, ushort>(
            Convert(ColorProfile.SRgb, PixelFormat.Rgb16, Cmyk, PixelFormat.Cmyk16, Words(wideRgb), 2)
        );
        ReadOnlySpan<ushort> wideInverted = MemoryMarshal.Cast<byte, ushort>(
            Convert(ColorProfile.SRgb, PixelFormat.Rgb16, Cmyk, inverted16, Words(wideRgb), 2)
        );
        for (int i = 0; i < wideTarget.Length; i++)
            Assert.InRange(wideInverted[i], 65535 - wideTarget[i] - 1, 65535 - wideTarget[i] + 1);
        Assert.Contains(target, ink => ink is > 0 and < 255);
    }

    [Fact]
    public void A_model_mismatch_names_both()
    {
        var source = Assert.Throws<ArgumentException>(() =>
            ColorTransform.Create(Cmyk, PixelFormat.Rgb8, ColorProfile.SRgb, PixelFormat.Rgb8)
        );
        Assert.Contains("Cmyk", source.Message, StringComparison.Ordinal);
        Assert.Contains("Rgb", source.Message, StringComparison.Ordinal);
        Assert.Equal("sourceFormat", source.ParamName);

        var target = Assert.Throws<ArgumentException>(() =>
            ColorTransform.Create(ColorProfile.SRgb, PixelFormat.Rgb8, Lab, PixelFormat.Gray8)
        );
        Assert.Contains("Lab", target.Message, StringComparison.Ordinal);
        Assert.Contains("Gray", target.Message, StringComparison.Ordinal);
        Assert.Equal("targetFormat", target.ParamName);

        // A planar format has a model no profile has.
        Assert.Throws<ArgumentException>(() =>
            ColorTransform.Create(ColorProfile.SRgb, PixelFormat.YCbCr420Planar8, ColorProfile.SRgb, PixelFormat.Rgb8)
        );
    }

    private static IEnumerable<PixelFormat> AllFormats()
    {
        foreach (SampleType sample in Enum.GetValues<SampleType>())
        {
            foreach (AlphaMode alpha in Enum.GetValues<AlphaMode>())
            {
                yield return new PixelFormat(ColorModel.Gray, sample, alpha);
                yield return new PixelFormat(ColorModel.Lab, sample, alpha);
                yield return new PixelFormat(ColorModel.Cmyk, sample, alpha);
                yield return new PixelFormat(ColorModel.Cmyk, sample, alpha, inverted: true);
                foreach (ChannelOrder order in new[] { ChannelOrder.Rgb, ChannelOrder.Bgr })
                {
                    yield return new PixelFormat(ColorModel.Rgb, sample, alpha, order);
                    if (alpha != AlphaMode.None)
                        yield return new PixelFormat(ColorModel.Rgb, sample, alpha, order, alphaFirst: true);
                }
            }
        }
    }

    // In sixteen-bit levels. Measured: 0 to 20 for a 16-bit or float format, one 8-bit level (257) for an 8-bit one,
    // and through the CMYK test profile's 9-point and 17-point tables 687, or three 8-bit levels at 8 bits.
    private static int Bound(PixelFormat format) =>
        format.ColorModel == ColorModel.Cmyk ? 5 * 257
        : format.SampleType == SampleType.UInt8 ? 2 * 257
        : 64;

    private static byte[] Convert(
        ColorProfile source,
        PixelFormat sourceFormat,
        ColorProfile target,
        PixelFormat targetFormat,
        byte[] pixels,
        int pixelCount
    )
    {
        ColorTransform transform = ColorTransform.Create(source, sourceFormat, target, targetFormat);
        var result = new byte[pixelCount * targetFormat.BytesPerPixel(0)];
        transform.Transform(pixels, result, pixelCount);
        return result;
    }

    private static byte[] Words(params ushort[] words) => MemoryMarshal.AsBytes<ushort>(words).ToArray();

    private static byte[] Bytes(float[] values) => MemoryMarshal.AsBytes<float>(values).ToArray();

    private static float[] Floats(byte[] bytes) => MemoryMarshal.Cast<byte, float>(bytes).ToArray();
}
