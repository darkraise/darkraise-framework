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
    public void UnsupportedPairs_ThrowNamingBothFormats(int pair)
    {
        var lab = new PixelFormat(ColorModel.Lab, SampleType.UInt8);
        var yCbCr = new PixelFormat(ColorModel.YCbCr, SampleType.UInt8);
        (PixelFormat from, PixelFormat to) = pair switch
        {
            0 => (PixelFormat.YCbCr420Planar8, PixelFormat.Rgba8),
            1 => (PixelFormat.Rgba8, PixelFormat.Cmyk8),
            2 => (PixelFormat.Rgba8, lab),
            3 => (lab, PixelFormat.Rgba8),
            4 => (yCbCr, PixelFormat.Rgba8),
            _ => (PixelFormat.Rgba8, yCbCr),
        };

        Assert.False(PixelConverter.CanConvert(from, to));
        var error = Assert.Throws<NotSupportedException>(() =>
            PixelConverter.ConvertRows(from, new byte[64], 16, to, new byte[64], 16, 1, 1)
        );
        Assert.Contains(from.ToString(), error.Message, StringComparison.Ordinal);
        Assert.Contains(to.ToString(), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Can_convert_exactly_the_spec_set()
    {
        PixelFormat[] formats = [.. EveryFormat()];
        var wrong = new List<string>();
        foreach (PixelFormat from in formats)
        {
            bool source =
                from.Layout == PixelLayout.Interleaved
                && (
                    from.ColorModel is ColorModel.Gray or ColorModel.Rgb
                    || (
                        from.ColorModel == ColorModel.Cmyk
                        && from.AlphaMode == AlphaMode.None
                        && from.SampleType is SampleType.UInt8 or SampleType.UInt16
                    )
                );
            foreach (PixelFormat to in formats)
            {
                bool target = to.Layout == PixelLayout.Interleaved && to.ColorModel is ColorModel.Gray or ColorModel.Rgb;
                if (PixelConverter.CanConvert(from, to) != (source && target))
                    wrong.Add($"{from} -> {to}");
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} pairs disagree, first: {string.Join(", ", wrong.Take(5))}");
    }

    private sealed record FormulaRow(PixelFormat From, double[] Source, PixelFormat To, double[] Expected);

    private static readonly PixelFormat PremultipliedRgba8 = new(
        ColorModel.Rgb,
        SampleType.UInt8,
        AlphaMode.Premultiplied,
        ChannelOrder.Rgb
    );

    private static readonly Dictionary<string, FormulaRow> FormulaRows = new()
    {
        ["gray 8-bit from RGB"] = new(PixelFormat.Rgb8, [200, 100, 50], PixelFormat.Gray8, [124]),
        ["gray 16-bit from RGB in 64-bit arithmetic"] = new(
            PixelFormat.Rgb16,
            [60000, 30000, 10000],
            PixelFormat.Gray16,
            [36690]
        ),
        ["gray float from RGB"] = new(
            new PixelFormat(ColorModel.Rgb, SampleType.Float32, channelOrder: ChannelOrder.Rgb),
            [0.8f, 0.4f, 0.2f],
            new PixelFormat(ColorModel.Gray, SampleType.Float32),
            [Bt601(0.8f, 0.4f, 0.2f)]
        ),
        ["straight to premultiplied 8-bit"] = new(PixelFormat.Rgba8, [200, 0, 0, 128], PremultipliedRgba8, [100, 0, 0, 128]),
        ["premultiplied to straight 8-bit"] = new(PremultipliedRgba8, [100, 0, 0, 128], PixelFormat.Rgba8, [199, 0, 0, 128]),
        ["premultiplied to straight at alpha 0"] = new(PremultipliedRgba8, [100, 50, 20, 0], PixelFormat.Rgba8, [0, 0, 0, 0]),
        ["premultiplied 8-bit to straight 16-bit at 16 bits"] = new(
            PremultipliedRgba8,
            [100, 0, 0, 128],
            PixelFormat.Rgba16,
            [51199, 0, 0, 32896]
        ),
        ["premultiplied to a target without alpha"] = new(PremultipliedRgba8, [100, 0, 0, 128], PixelFormat.Rgb8, [199, 0, 0]),
        ["float to 8-bit clamps, maps NaN to 0 and rounds half to even"] = new(
            PixelFormat.RgbaFloat,
            [double.NaN, 1.5, -0.1, 0.5],
            PixelFormat.Rgba8,
            [0, 255, 0, 128]
        ),
        ["float to float keeps values outside 0-1"] = new(
            PixelFormat.RgbaFloat,
            [1.5, -0.25, 0.5, 1],
            PixelFormat.RgbaHalf,
            [1.5, -0.25, 0.5, 1]
        ),
        ["integer to float divides by the maximum, a missing alpha is 1"] = new(
            PixelFormat.Rgb8,
            [255, 0, 51],
            PixelFormat.RgbaFloat,
            [1, 0, Divide(51, 255), 1]
        ),
        ["plain CMYK to RGB"] = new(PixelFormat.Cmyk8, [0, 255, 255, 0], PixelFormat.Rgb8, [255, 0, 0]),
        ["inverted CMYK to RGB"] = new(
            new PixelFormat(ColorModel.Cmyk, SampleType.UInt8, inverted: true),
            [255, 0, 0, 255],
            PixelFormat.Rgb8,
            [255, 0, 0]
        ),
        ["CMYK to gray through RGB"] = new(PixelFormat.Cmyk8, [50, 100, 150, 30], PixelFormat.Gray8, [145]),
        ["both premultiplied: no alpha step"] = new(
            PremultipliedRgba8,
            [100, 50, 20, 128],
            new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Bgr, alphaFirst: true),
            [128, 20, 50, 100]
        ),
    };

    public static TheoryData<string> FormulaRowNames() => [.. FormulaRows.Keys];

    [Theory]
    [MemberData(nameof(FormulaRowNames))]
    public void Formulas_on_enumerated_samples(string row)
    {
        FormulaRow formula = FormulaRows[row];
        byte[] source = new byte[formula.From.MinStride(0, 1)];
        for (int c = 0; c < formula.Source.Length; c++)
            WriteValue(source, c, formula.From.SampleType, formula.Source[c]);
        byte[] destination = new byte[formula.To.MinStride(0, 1)];

        PixelConverter.ConvertRows(formula.From, source, source.Length, formula.To, destination, destination.Length, 1, 1);

        double[] actual =
        [
            .. Enumerable.Range(0, formula.Expected.Length).Select(c => ReadValue(destination, c, formula.To.SampleType)),
        ];
        Assert.Equal(formula.Expected, actual);
    }

    // The pairs PixelConverter supported before its set was widened, with the SHA-256 of their output.
    private static readonly Dictionary<string, string> TodaysGoldens = new()
    {
        ["Gray8->Bgra8"] = "40E8103B0A14844084919968E8FE05FE165E753572580BD28229BABC982403D9",
        ["Gray8->Bgra16"] = "A3FB8260958828F279692252378AD915CC00594829629693E86BDA46F23B96A9",
        ["Gray8->Rgba8"] = "40E8103B0A14844084919968E8FE05FE165E753572580BD28229BABC982403D9",
        ["Gray8->Rgba16"] = "A3FB8260958828F279692252378AD915CC00594829629693E86BDA46F23B96A9",
        ["Gray16->Bgra8"] = "E2875D5CC127A3C7C140DC7606232EEB053B4E7DD9A3FF7D77F9BE2EBE3CF549",
        ["Gray16->Bgra16"] = "789EEBCFEB20E98DFE2BD3D3DED87F7B6B6D70834995422E3C4DA0533A0B3156",
        ["Gray16->Rgba8"] = "E2875D5CC127A3C7C140DC7606232EEB053B4E7DD9A3FF7D77F9BE2EBE3CF549",
        ["Gray16->Rgba16"] = "789EEBCFEB20E98DFE2BD3D3DED87F7B6B6D70834995422E3C4DA0533A0B3156",
        ["GrayAlpha8->Bgra8"] = "1E6714AE10D8A83EA6D80DD9D9BC03D9C50AA72753695D248DBFC7F5C844B0BC",
        ["GrayAlpha8->Bgra16"] = "77A75A9AA112397DD7B95DD41910FB5240EFE6444F75137EA3D14FEB42CB5272",
        ["GrayAlpha8->Rgba8"] = "1E6714AE10D8A83EA6D80DD9D9BC03D9C50AA72753695D248DBFC7F5C844B0BC",
        ["GrayAlpha8->Rgba16"] = "77A75A9AA112397DD7B95DD41910FB5240EFE6444F75137EA3D14FEB42CB5272",
        ["GrayAlpha16->Bgra8"] = "1ECFFF8A041468C7CA65919B74965195DDEBE9C2B5A168727A19691A3F91C479",
        ["GrayAlpha16->Bgra16"] = "4CFF1629CBB77693B1051562228E02BFFABA3E91EE81DD140C47AE49A932E0BC",
        ["GrayAlpha16->Rgba8"] = "1ECFFF8A041468C7CA65919B74965195DDEBE9C2B5A168727A19691A3F91C479",
        ["GrayAlpha16->Rgba16"] = "4CFF1629CBB77693B1051562228E02BFFABA3E91EE81DD140C47AE49A932E0BC",
        ["Rgb8->Bgra8"] = "2F2B8D4FADD11CF6527FEAFA20CBC0AB436D30F1B07BB34E3121E88DDD95139B",
        ["Rgb8->Bgra16"] = "1DC315D0BFE8498AD24C865393DB4470F718834E001F18A505751367744C455A",
        ["Rgb8->Rgba8"] = "593619AA2AB1AE79556DFE88CCACBFFC03D73974681E09B20147BBBF8764534D",
        ["Rgb8->Rgba16"] = "8105EA4285AC17B0548C7996EF08B60A915219E6861498D3286692531F03BFB4",
        ["Rgb16->Bgra8"] = "48F454185A6E3D79CA1173F663959E2CD1530C632FABA9072653B29791FCB91E",
        ["Rgb16->Bgra16"] = "B0B4FDA7F3FAB41A9A5F70ED0DE4B732A6858C02326F5F2F2C29B964AFADFBD4",
        ["Rgb16->Rgba8"] = "3852DEAF3537DFB699FB1050D7F476A4D27175A74169D1B2AA7D05AB378FC93E",
        ["Rgb16->Rgba16"] = "FD140AD8746401AB1B750FD61E421998D2031C96FB2A6F1C723379A4118A97D8",
        ["Rgba8->Bgra8"] = "87878FBDC4D1D60BD06B335222C490F4AC3355F0301DA333EAB1EC27E5C915BD",
        ["Rgba8->Bgra16"] = "13D26B8FF770AEFEC5AAD4732D7FE81C5BA7F223C14F1D6123ADE8BF0B8047C7",
        ["Rgba8->Rgba8"] = "54D58717909A8F684865992A6347B52CC3CF6D31AC12E29F5A33086613F07796",
        ["Rgba8->Rgba16"] = "125B10F0F30103C9850AD83B29DE3F02D12F5B5A264907E6E4FA6B7C7D9B9E07",
        ["Rgba16->Bgra8"] = "109D8D53F97E3E4446DA1A99AB46DF19CC7A27E46878E378990CFEF364E7BBB0",
        ["Rgba16->Bgra16"] = "13416287C1E3EC8A01699FE44CCBD2C384292791E0A5D708E005341CED9C44DD",
        ["Rgba16->Rgba8"] = "46A94EBCD44EDBBFA14DB28EBA259D006A8D298C03BF133A66B112EC68FBA31D",
        ["Rgba16->Rgba16"] = "A5EE54D89D174E1987EE6024984323604DF55BD52B2683AC38F90B2EF9EDEAA3",
        ["Bgra8->Bgra8"] = "54D58717909A8F684865992A6347B52CC3CF6D31AC12E29F5A33086613F07796",
        ["Bgra8->Bgra16"] = "125B10F0F30103C9850AD83B29DE3F02D12F5B5A264907E6E4FA6B7C7D9B9E07",
        ["Bgra8->Rgba8"] = "87878FBDC4D1D60BD06B335222C490F4AC3355F0301DA333EAB1EC27E5C915BD",
        ["Bgra8->Rgba16"] = "13D26B8FF770AEFEC5AAD4732D7FE81C5BA7F223C14F1D6123ADE8BF0B8047C7",
        ["Bgra16->Bgra8"] = "46A94EBCD44EDBBFA14DB28EBA259D006A8D298C03BF133A66B112EC68FBA31D",
        ["Bgra16->Bgra16"] = "A5EE54D89D174E1987EE6024984323604DF55BD52B2683AC38F90B2EF9EDEAA3",
        ["Bgra16->Rgba8"] = "109D8D53F97E3E4446DA1A99AB46DF19CC7A27E46878E378990CFEF364E7BBB0",
        ["Bgra16->Rgba16"] = "13416287C1E3EC8A01699FE44CCBD2C384292791E0A5D708E005341CED9C44DD",
    };

    public static TheoryData<string> TodaysPairs() => [.. TodaysGoldens.Keys];

    [Theory]
    [MemberData(nameof(TodaysPairs))]
    public void Todays_pairs_are_byte_identical(string pair)
    {
        string[] names = pair.Split("->");
        PixelFormat from = Formats[names[0]];
        PixelFormat to = Formats[names[1]];
        var random = new Random(13);
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256
        );
        for (int batch = 0; batch < 10; batch++)
        {
            const int rows = 100;
            int width = random.Next(1, 68);
            int sourceStride = from.MinStride(0, width) + random.Next(8);
            int destinationStride = to.MinStride(0, width) + random.Next(8);
            byte[] source = new byte[sourceStride * rows];
            random.NextBytes(source);
            byte[] destination = new byte[destinationStride * rows];
            PixelConverter.ConvertRows(from, source, sourceStride, to, destination, destinationStride, width, rows);
            hash.AppendData(destination);
        }

        string actual = System.Convert.ToHexString(hash.GetHashAndReset());
        if (TodaysGoldens[pair].Length == 0)
            Assert.Fail($"capture {pair} {actual}");
        Assert.Equal(TodaysGoldens[pair], actual);
    }

    private static readonly ChromaSubsampling?[] Subsamplings = [null, .. Enum.GetValues<ChromaSubsampling>()];

    private static IEnumerable<PixelFormat> EveryFormat()
    {
        foreach (ColorModel model in Enum.GetValues<ColorModel>())
        foreach (SampleType sample in Enum.GetValues<SampleType>())
        foreach (AlphaMode alpha in Enum.GetValues<AlphaMode>())
        foreach (ChannelOrder order in Enum.GetValues<ChannelOrder>())
        foreach (bool alphaFirst in new[] { false, true })
        foreach (bool inverted in new[] { false, true })
        foreach (ChromaSubsampling? subsampling in Subsamplings)
        {
            PixelFormat? format;
            try
            {
                format = new PixelFormat(
                    model,
                    sample,
                    alpha,
                    order,
                    alphaFirst,
                    subsampling is null ? PixelLayout.Interleaved : PixelLayout.Planar,
                    subsampling,
                    inverted
                );
            }
            catch (ArgumentException)
            {
                format = null;
            }

            if (format is { } valid)
                yield return valid;
        }
    }

    private static double Bt601(float r, float g, float b) => (0.299f * r) + (0.587f * g) + (0.114f * b);

    private static double Divide(float value, float max) => value / max;

    private static void WriteValue(byte[] buffer, int sample, SampleType type, double value)
    {
        switch (type)
        {
            case SampleType.UInt8:
                buffer[sample] = (byte)value;
                break;
            case SampleType.UInt16:
                WriteSample(buffer, sample * 2, (int)value, wide: true);
                break;
            case SampleType.Float16:
                Half half = (Half)value;
                MemoryMarshal.Write(buffer.AsSpan(sample * 2, 2), in half);
                break;
            default:
                float single = (float)value;
                MemoryMarshal.Write(buffer.AsSpan(sample * 4, 4), in single);
                break;
        }
    }

    private static double ReadValue(byte[] buffer, int sample, SampleType type) =>
        type switch
        {
            SampleType.UInt8 => buffer[sample],
            SampleType.UInt16 => ReadSample(buffer, sample * 2, wide: true),
            SampleType.Float16 => (double)MemoryMarshal.Read<Half>(buffer.AsSpan(sample * 2, 2)),
            _ => MemoryMarshal.Read<float>(buffer.AsSpan(sample * 4, 4)),
        };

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
