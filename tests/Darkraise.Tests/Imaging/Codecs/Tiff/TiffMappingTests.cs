using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// D3's mapping and D5's alpha proved without the reference tool: hand-computed values for the depths, sample formats
// and photometrics, the depth/ pictures of one flower at every depth agreeing with its 16-bit one, and each planar
// picture equal to its chunky twin.
public sealed class TiffMappingTests
{
    [Fact]
    public void Three_bit_rgb_rounds_to_nearest_eight_bit_values()
    {
        (PixelFormat format, byte[] pixels) = Decode(Page(3, 3, 3, 2, Row(3, true, 0, 1, 2, 3, 4, 5, 6, 7, 3)));

        Assert.Equal(PixelFormat.Rgb8, format);
        Assert.Equal((byte[])[0, 36, 73, 109, 146, 182, 219, 255, 109], pixels);
    }

    // Widths around the pixels a byte packs, so whole bytes and a row's last few pixels are both read.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 3)]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 3)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    [InlineData(4, 3)]
    public void Rows_of_packed_samples_give_each_pixel_its_value(int bits, int photometric)
    {
        var random = new Random(4100 + (bits * 10) + photometric);
        int entries = 1 << bits;
        int[] map = [.. Enumerable.Range(0, 3 * entries).Select(_ => random.Next(65536))];
        for (int width = 1; width <= 35; width++)
        {
            int[] samples = [.. Enumerable.Range(0, width).Select(_ => random.Next(entries))];
            byte[] file = Page(
                width,
                bits,
                1,
                photometric,
                Row(bits, true, [.. samples.Select(v => (long)v)]),
                p =>
                {
                    if (photometric == 3)
                        p.Short(320, map);
                }
            );

            (_, byte[] pixels) = Decode(file);

            byte[] expected =
                photometric == 3
                    ? [.. samples.SelectMany(v => Enumerable.Range(0, 3).Select(c => (byte)(map[(c * entries) + v] >> 8)))]
                    : [.. samples.Select(v => (byte)((photometric == 0 ? entries - 1 - v : v) * 255 / (entries - 1)))];
            Assert.Equal(expected, pixels);
        }
    }

    [Fact]
    public void Low_bit_cmyk_is_scaled_and_never_inverted()
    {
        (PixelFormat format, byte[] pixels) = Decode(Page(2, 4, 4, 5, Row(4, true, 0, 1, 2, 3, 12, 13, 14, 15)));
        Assert.Equal(PixelFormat.Cmyk8, format);
        Assert.Equal((byte[])[0, 17, 34, 51, 204, 221, 238, 255], pixels);

        (format, pixels) = Decode(Page(1, 12, 4, 5, Row(12, true, 0, 1, 2048, 4095)));
        Assert.Equal(PixelFormat.Cmyk16, format);
        Assert.Equal((ushort[])[0, 16, 32776, 65535], Wide(pixels));
    }

    [Fact]
    public void A_palette_with_wide_entries_keeps_their_high_bytes_and_a_narrow_one_its_entries()
    {
        int[] map = new int[3 * 65536];
        for (int i = 0; i < 65536; i++)
        {
            map[i] = i;
            map[65536 + i] = 65535 - i;
            map[131072 + i] = 0x1234;
        }

        (PixelFormat format, byte[] pixels) = Decode(Page(2, 16, 1, 3, Row(16, true, 0, 65535), p => p.Short(320, map)));
        Assert.Equal(PixelFormat.Rgb8, format);
        Assert.Equal((byte[])[0, 255, 0x12, 255, 0, 0x12], pixels);

        int[] narrow = [0, 10, 20, 30, 255, 200, 100, 0, 1, 2, 3, 4];
        (_, pixels) = Decode(Page(2, 2, 1, 3, Row(2, true, 3, 1), p => p.Short(320, narrow)));
        Assert.Equal((byte[])[30, 0, 4, 10, 200, 2], pixels);
    }

    [Fact]
    public void A_colour_map_value_past_16_bits_is_ignored_as_libtiff_ignores_it()
    {
        // TIFFReadDirEntryShortArray refuses the map, so the 8-bit page reads as gray, as with no map at all.
        TiffTestDirectory? page = null;
        byte[] file = Page(
            1,
            8,
            1,
            3,
            [7],
            p => page = p.Entry(320, 4, [.. Enumerable.Range(0, 768).Select(i => i == 5 ? 70_000UL : (ulong)i)])
        );
        Assert.NotNull(page);

        (PixelFormat format, byte[] pixels) = Decode(file);
        Assert.Equal(PixelFormat.Gray8, format);
        Assert.Equal((byte[])[7], pixels);
    }

    [Fact]
    public void Signed_samples_are_read_as_unsigned_after_their_sign_bit_flips()
    {
        (PixelFormat format, byte[] pixels) = Decode(Page(4, 8, 1, 1, Row(8, true, 0x80, 0xFF, 0x00, 0x7F), SignedInts));
        Assert.Equal(PixelFormat.Gray8, format);
        Assert.Equal((byte[])[0, 127, 128, 255], pixels);

        (_, pixels) = Decode(Page(3, 16, 1, 1, Row(16, true, 0x8000, 0, 0x7FFF), SignedInts));
        Assert.Equal((ushort[])[0, 32768, 65535], Wide(pixels));

        (_, pixels) = Decode(Page(3, 4, 1, 1, Row(4, true, 0b1000, 0b0111, 0b1111), SignedInts));
        Assert.Equal((byte[])[0, 255, 119], pixels);
    }

    [Fact]
    public void Integers_above_16_bits_become_floats_from_0_to_1()
    {
        (PixelFormat format, byte[] pixels) = Decode(Page(3, 24, 1, 1, Row(24, true, 0, 0x800000, 0xFFFFFF)));
        Assert.Equal(new PixelFormat(ColorModel.Gray, SampleType.Float32), format);
        Assert.Equal((float[])[0f, BitConverter.UInt32BitsToSingle(0x3F000001), 1f], Floats(pixels));

        (_, pixels) = Decode(Page(3, 32, 1, 1, Row(32, false, 0, 0x80000000, 0xFFFFFFFF), little: false));
        Assert.Equal((float[])[0f, 0.5f, 1f], Floats(pixels));
    }

    [Fact]
    public void Floats_are_delivered_as_stored_and_24_bit_ones_widen_exactly()
    {
        uint[] bits = [BitConverter.SingleToUInt32Bits(1.5f), 0x80000000, 0x7FC00001, 0x7F800000];
        (PixelFormat format, byte[] pixels) = Decode(Page(4, 32, 1, 1, Row(32, true, [.. bits.Select(b => (long)b)]), Floats3));
        Assert.Equal(new PixelFormat(ColorModel.Gray, SampleType.Float32), format);
        Assert.Equal(bits, MemoryMarshal.Cast<byte, uint>(pixels).ToArray());

        (_, pixels) = Decode(Page(3, 24, 1, 1, Row(24, true, 0x3F0000, 0xC00000, 0x008000), Floats3));
        Assert.Equal((float[])[1f, -2f, MathF.Pow(2, -63)], Floats(pixels));

        (format, pixels) = Decode(Page(2, 16, 1, 1, Row(16, true, 0x3C00, 0x8000), Floats3));
        Assert.Equal(new PixelFormat(ColorModel.Gray, SampleType.Float16), format);
        Assert.Equal((ushort[])[0x3C00, 0x8000], Wide(pixels));
    }

    [Theory]
    [InlineData(1, 1, 255)]
    [InlineData(2, 1, 255)]
    [InlineData(4, 5, 255)]
    [InlineData(8, 200, 255)]
    [InlineData(12, 100, 65535)]
    [InlineData(16, 1000, 65535)]
    public void WhiteIsZero_inverts_the_stored_integer_before_scaling(int bits, long middle, int white)
    {
        long max = (1L << bits) - 1;
        (_, byte[] pixels) = Decode(Page(3, bits, 1, 0, Row(bits, true, 0, middle, max)));
        long expected = ((max - middle) * white + (max / 2)) / max;

        long[] values = bits <= 8 ? [.. pixels.Select(p => (long)p)] : [.. Wide(pixels).Select(p => (long)p)];
        Assert.Equal((long[])[white, expected, 0], values);
    }

    [Fact]
    public void WhiteIsZero_inverts_wide_integers_and_floats()
    {
        (_, byte[] pixels) = Decode(Page(2, 24, 1, 0, Row(24, true, 0, 0xFFFFFF)));
        Assert.Equal((float[])[1f, 0f], Floats(pixels));

        (_, pixels) = Decode(Page(1, 32, 1, 0, Row(32, true, BitConverter.SingleToUInt32Bits(0.25f)), Floats3));
        Assert.Equal((float[])[0.75f], Floats(pixels));

        (_, pixels) = Decode(Page(1, 16, 1, 0, Row(16, true, 0x3400), Floats3));
        Assert.Equal((ushort[])[0x3A00], Wide(pixels));
    }

    [Fact]
    public void Each_kind_of_alpha_is_kept_or_dropped_as_D5_says()
    {
        byte[] rgba = Row(8, true, 10, 20, 30, 40);
        (PixelFormat format, byte[] pixels) = Decode(Page(1, 8, 4, 2, rgba, p => p.Short(338, 2)));
        Assert.Equal(PixelFormat.Rgba8, format);
        Assert.Equal((byte[])[10, 20, 30, 40], pixels);

        (format, pixels) = Decode(Page(1, 8, 4, 2, rgba, p => p.Short(338, 1)));
        Assert.Equal(new PixelFormat(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Rgb), format);
        Assert.Equal((byte[])[10, 20, 30, 40], pixels);

        foreach (Action<TiffTestDirectory>? unspecified in new Action<TiffTestDirectory>?[] { null, p => p.Short(338, 0) })
        {
            (format, pixels) = Decode(Page(1, 8, 4, 2, rgba, unspecified));
            Assert.Equal(PixelFormat.Rgb8, format);
            Assert.Equal((byte[])[10, 20, 30], pixels);
        }

        byte[] gray = Row(8, true, 50, 60, 70);
        (format, pixels) = Decode(Page(1, 8, 3, 1, gray, p => p.Short(338, 0, 2)));
        Assert.Equal(PixelFormat.GrayAlpha8, format);
        Assert.Equal((byte[])[50, 70], pixels);

        (format, pixels) = Decode(Page(1, 8, 3, 1, gray, p => p.Short(338, 2, 1)));
        Assert.Equal(PixelFormat.GrayAlpha8, format);
        Assert.Equal((byte[])[50, 60], pixels);

        (format, pixels) = Decode(Page(1, 8, 5, 5, Row(8, true, 1, 2, 3, 4, 5), p => p.Short(338, 2)));
        Assert.Equal(PixelFormat.Cmyk8, format);
        Assert.Equal((byte[])[1, 2, 3, 4], pixels);

        uint[] floats = [BitConverter.SingleToUInt32Bits(0.25f), BitConverter.SingleToUInt32Bits(0.5f)];
        (format, pixels) = Decode(
            Page(1, 32, 2, 0, Row(32, true, [.. floats.Select(f => (long)f)]), p => Floats3(p.Short(338, 2)))
        );
        Assert.Equal(new PixelFormat(ColorModel.Gray, SampleType.Float32, AlphaMode.Straight), format);
        Assert.Equal((float[])[0.75f, 0.5f], Floats(pixels));
    }

    public static TheoryData<string, int> DepthPictures() =>
        new()
        {
            { "minisblack", 2 },
            { "minisblack", 4 },
            { "minisblack", 6 },
            { "minisblack", 8 },
            { "minisblack", 10 },
            { "minisblack", 12 },
            { "minisblack", 14 },
            { "rgb-contig", 2 },
            { "rgb-contig", 4 },
            { "rgb-contig", 8 },
            { "rgb-contig", 10 },
            { "rgb-contig", 12 },
            { "rgb-contig", 14 },
            { "rgb-planar", 2 },
            { "rgb-planar", 4 },
            { "rgb-planar", 8 },
            { "rgb-planar", 10 },
            { "rgb-planar", 12 },
            { "rgb-planar", 14 },
            { "separated-contig", 8 },
            { "separated-planar", 8 },
        };

    // One step of the picture's depth plus half a delivered step: the two quantize the same flower.
    [Theory]
    [MemberData(nameof(DepthPictures))]
    public void A_depth_picture_is_within_a_step_of_the_16_bit_one(string kind, int depth)
    {
        double[] reference = Sixteen($"depth-flower-{kind}-16");
        double[] picture = Sixteen($"depth-flower-{kind}-{depth:00}");
        double allowed = (65535.0 / ((1 << depth) - 1)) + (depth <= 8 ? 257 / 2.0 : 0.5);

        Assert.Equal(reference.Length, picture.Length);
        Assert.All(Enumerable.Range(0, picture.Length), i => Assert.InRange(Math.Abs(picture[i] - reference[i]), 0.0, allowed));
    }

    [Theory]
    [InlineData("minisblack")]
    [InlineData("rgb-contig")]
    [InlineData("rgb-planar")]
    public void The_32_bit_pictures_are_within_a_16_bit_step_and_the_24_bit_ones_equal_the_8_bit_ones(string kind)
    {
        double[] sixteen = Sixteen($"depth-flower-{kind}-16");
        double[] wide = Sixteen($"depth-flower-{kind}-32");
        Assert.All(Enumerable.Range(0, wide.Length), i => Assert.InRange(Math.Abs(wide[i] - sixteen[i]), 0.0, 1.01));

        double[] eight = Sixteen($"depth-flower-{kind}-08");
        double[] twentyFour = Sixteen($"depth-flower-{kind}-24");
        Assert.All(Enumerable.Range(0, eight.Length), i => Assert.InRange(Math.Abs(twentyFour[i] - eight[i]), 0.0, 0.01));
    }

    public static TheoryData<string, int> PlanarPictures() =>
        new()
        {
            { "rgb", 2 },
            { "rgb", 4 },
            { "rgb", 8 },
            { "rgb", 10 },
            { "rgb", 12 },
            { "rgb", 14 },
            { "rgb", 16 },
            { "rgb", 24 },
            { "rgb", 32 },
            { "separated", 8 },
            { "separated", 16 },
        };

    // The planar pictures store the chunky ones' samples one plane at a time.
    [Theory]
    [MemberData(nameof(PlanarPictures))]
    public void A_planar_picture_decodes_as_its_chunky_twin(string kind, int depth)
    {
        (PixelFormat format, byte[] pixels) = Decode(Picture($"depth-flower-{kind}-planar-{depth:00}"));
        (PixelFormat chunkyFormat, byte[] chunky) = Decode(Picture($"depth-flower-{kind}-contig-{depth:00}"));

        Assert.Equal(chunkyFormat, format);
        Assert.Equal(chunky, pixels);
    }

    // With target, through a ConvertingSink to that format, which takes D4's offer of a Lab page.
    internal static (PixelFormat Format, byte[] Pixels) Decode(
        byte[] file,
        DecodeLimits? limits = null,
        PixelFormat? target = null,
        CancellationToken cancellationToken = default
    )
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        IPixelSink into = target is { } format ? new ConvertingSink(sink, format) : sink;
        new TiffCodec().Decode(source, new DecodeRequest { Limits = limits ?? DecodeLimits.Default }, into, cancellationToken);
        using PixelBuffer buffer = sink.TakeBuffer();
        int rowBytes = buffer.Width * buffer.Format.BytesPerPixel(0);
        var pixels = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(pixels.AsSpan(y * rowBytes));
        return (buffer.Format, pixels);
    }

    // libtiff's tables with the default coefficients and ReferenceBlackWhite map Y to itself, and neutral chroma (128)
    // adds nothing. Cr 228 is 100 above it: red gains (91881 x 100 + 32768) >> 16 = 140 and green
    // (-46802 x 100 + 32768) >> 16 = -71, the fixed-point 1.402 = FIX(2 - 2 x 0.299) and
    // -0.714 = -FIX(0.299 x 1.402 / 0.587); blue is unchanged, and red clamps at 255.
    [Fact]
    public void YCbCr_1x4_units_hold_a_column_of_four_lumas_and_one_chroma_pair()
    {
        byte[] units = [10, 20, 30, 40, 128, 128, 100, 110, 120, 130, 128, 228];

        (PixelFormat format, byte[] pixels) = Decode(YCbCrPage(2, 4, 1, 4, units));

        Assert.Equal(PixelFormat.Rgb8, format);
        Assert.Equal(
            (byte[])[10, 10, 10, 240, 29, 100, 20, 20, 20, 250, 39, 110, 30, 30, 30, 255, 49, 120, 40, 40, 40, 255, 59, 130],
            pixels
        );
    }

    [Fact]
    public void YCbCr_2x4_units_hold_four_rows_of_two_lumas_and_one_chroma_pair()
    {
        byte[] units = [1, 2, 3, 4, 5, 6, 7, 8, 128, 128, 100, 101, 102, 103, 104, 105, 106, 107, 128, 228];

        (PixelFormat format, byte[] pixels) = Decode(YCbCrPage(4, 4, 2, 4, units));

        Assert.Equal(PixelFormat.Rgb8, format);
        byte[] expected = new byte[4 * 4 * 3];
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
        {
            int luma = x < 2 ? 1 + (y * 2) + x : 100 + (y * 2) + (x - 2);
            byte[] rgb = x < 2 ? [(byte)luma, (byte)luma, (byte)luma] : [(byte)(luma + 140), (byte)(luma - 71), (byte)luma];
            rgb.CopyTo(expected, ((y * 4) + x) * 3);
        }

        Assert.Equal(expected, pixels);
    }

    [Fact]
    public void CIELab_and_ICCLab_are_delivered_in_ColorTransform_s_encoding()
    {
        var lab8 = new PixelFormat(ColorModel.Lab, SampleType.UInt8);
        var lab16 = new PixelFormat(ColorModel.Lab, SampleType.UInt16);

        // CIELab's a and b are signed: 0, -1 and -128 are delivered as 128, 127 and 0, and 127 as 255.
        (PixelFormat format, byte[] pixels) = Decode(Page(2, 8, 3, 8, [255, 0x00, 0xFF, 0, 0x80, 0x7F]));
        Assert.Equal(lab8, format);
        Assert.Equal((byte[])[255, 128, 127, 0, 0, 255], pixels);

        // ICCLab's 8-bit encoding is the delivered one.
        (format, pixels) = Decode(Page(2, 8, 3, 9, [255, 0x00, 0xFF, 0, 0x80, 0x7F]));
        Assert.Equal(lab8, format);
        Assert.Equal((byte[])[255, 0x00, 0xFF, 0, 0x80, 0x7F], pixels);

        // At 16 bits CIELab's a and b count 1/256: ((s + 32768) x 257 + 128) / 256, clamped.
        (format, pixels) = Decode(Page(2, 16, 3, 8, Row(16, true, 65535, 0x0000, 0x7FFF, 0, 0x8000, 0xFFFF)));
        Assert.Equal(lab16, format);
        Assert.Equal((ushort[])[65535, 32896, 65535, 0, 0, 32895], Wide(pixels));

        // ICCLab's older 16-bit encoding tops out at 0xFF00: (v x 257 + 128) / 256, clamped, for every channel.
        (format, pixels) = Decode(Page(2, 16, 3, 9, Row(16, true, 0xFF00, 0x8000, 0xFFFF, 0, 0x0100, 0x7F80)));
        Assert.Equal(lab16, format);
        Assert.Equal((ushort[])[65535, 32896, 65535, 0, 257, 32768], Wide(pixels));
    }

    // D50 white and black land on sRGB's white and black; L = 50.2 (stored 128) is Y = (66.196 / 116)^3 = 0.1858,
    // encoded as 0.4683, which is 119.4 at 8 bits.
    [Fact]
    public void A_Lab_page_is_converted_to_sRGB_when_the_sink_takes_the_RGB_offer()
    {
        byte[] file = Page(3, 8, 3, 8, [255, 0, 0, 0, 0, 0, 128, 0, 0]);

        (PixelFormat format, byte[] pixels) = Decode(file, target: PixelFormat.Rgb8);
        Assert.Equal(PixelFormat.Rgb8, format);
        Assert.Equal((byte[])[255, 255, 255, 0, 0, 0, 119, 119, 119], pixels);

        (format, pixels) = Decode(file, target: PixelFormat.Rgb16);
        Assert.Equal(PixelFormat.Rgb16, format);
        Assert.Equal(65535, Wide(pixels)[0]);
        Assert.Equal(0, Wide(pixels)[3]);
        Assert.InRange(Wide(pixels)[6], 119 * 257, 120 * 257);
    }

    // A YCbCr page of one strip of data units.
    private static byte[] YCbCrPage(int width, int height, int horizontal, int vertical, byte[] units)
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(width, height, 8, 3, 6)).Strip(units).Short(530, horizontal, vertical);
        return tiff.Build();
    }

    // One page of one row.
    private static byte[] Page(
        int width,
        int bits,
        int samples,
        int photometric,
        byte[] data,
        Action<TiffTestDirectory>? more = null,
        bool little = true
    )
    {
        var tiff = new TiffTestFile(little);
        TiffTestDirectory page = tiff.Add(tiff.Page(width, 1, bits, samples, photometric)).Strip(data);
        more?.Invoke(page);
        return tiff.Build();
    }

    // One row as the file stores it: 8, 16, 24 and 32-bit samples in the file's byte order, every other depth packed
    // most significant bit first and padded to a byte.
    private static byte[] Row(int bits, bool little, params long[] samples)
    {
        if (bits % 8 == 0)
        {
            int size = bits / 8;
            var bytes = new byte[samples.Length * size];
            for (int i = 0; i < samples.Length; i++)
            for (int b = 0; b < size; b++)
                bytes[(i * size) + b] = (byte)(samples[i] >> (8 * (little ? b : size - 1 - b)));
            return bytes;
        }

        var row = new byte[((samples.Length * bits) + 7) / 8];
        long bit = 0;
        foreach (long sample in samples)
        {
            for (int b = bits - 1; b >= 0; b--, bit++)
            {
                if (((sample >> b) & 1) != 0)
                    row[bit >> 3] |= (byte)(0x80 >> (int)(bit & 7));
            }
        }

        return row;
    }

    private static void SignedInts(TiffTestDirectory page) => page.Short(339, 2);

    private static void Floats3(TiffTestDirectory page) => page.Short(339, 3);

    private static ushort[] Wide(byte[] pixels) => MemoryMarshal.Cast<byte, ushort>(pixels).ToArray();

    private static float[] Floats(byte[] pixels) => MemoryMarshal.Cast<byte, float>(pixels).ToArray();

    // D9: every APPn before a JPEG segment's first scan is removed, past fill bytes (legal before any marker) and stray
    // bytes (which libjpeg skips with a warning) too, so the photometric tag and not a JFIF or Adobe segment decides the
    // colour space. A JFIF APP0 would make RGB samples YCbCr, and an APP14 of transform 2 make stored inks YCCK; the
    // pages still give their samples as stored, as libtiff does.
    [Theory]
    [InlineData("jpeg-rgb", 0xFF, 0xE0)]
    [InlineData("jpeg-rgb", 0x00, 0xE0)]
    [InlineData("jpeg-cmyk", 0xFF, 0xEE)]
    [InlineData("jpeg-cmyk", 0x00, 0xEE)]
    public void An_APPn_after_a_fill_or_stray_byte_leaves_a_JPEG_page_s_samples_as_stored(string id, byte before, int app)
    {
        byte[] original = Picture(id);
        byte[] segment =
            app == 0xE0 ? JfifApp0 : [0xFF, 0xEE, 0x00, 0x0E, .. "Adobe"u8, 0x00, 0x64, 0x00, 0x00, 0x00, 0x00, 0x02];

        (PixelFormat expectedFormat, byte[] expected) = Decode(original);
        (PixelFormat format, byte[] pixels) = Decode(WithFirstStripPrefixed(original, [before, .. segment]));

        Assert.Equal(expectedFormat, format);
        Assert.Equal(expected, pixels);
    }

    // libjpeg skips a fill byte before a marker and a stray byte after a segment, here D9: once the APP0 between them is
    // removed the two must not read as an EOI.
    [Fact]
    public void A_fill_byte_before_a_removed_APPn_does_not_join_the_byte_after_it_into_a_marker()
    {
        byte[] original = Picture("jpeg-rgb");

        Assert.Equal(Decode(original).Pixels, Decode(WithFirstStripPrefixed(original, [0xFF, .. JfifApp0, 0xD9])).Pixels);
    }

    // libtiff reverses the bits of a FillOrder 2 segment for every compression but JPEG.
    [Fact]
    public void A_JPEG_page_in_FillOrder_2_reads_its_bytes_as_stored()
    {
        byte[] expected = Decode(GrayJpegPage().Build()).Pixels;
        TiffTestFile tiff = GrayJpegPage();
        tiff.Chain[0].Short(266, 2);

        Assert.Equal(expected, Decode(tiff.Build()).Pixels);
    }

    // A 16x16 gray page of one strip, a JPEG of a horizontal gradient.
    private static TiffTestFile GrayJpegPage()
    {
        using PixelBuffer gray = PixelBuffer.Allocate(16, 16, PixelFormat.Gray8);
        for (int y = 0; y < 16; y++)
        for (int x = 0; x < 16; x++)
            gray.GetRow(0, y)[x] = (byte)(x * 17);
        using var stream = new MemoryStream();
        new Darkraise.Imaging.Codecs.Jpeg.JpegCodec().Encode(
            [new EncodeFrame(gray)],
            stream,
            new EncoderOptions(),
            CancellationToken.None
        );

        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(16, 16)).Remove(259).Short(259, 7).Strip(stream.ToArray());
        return tiff;
    }

    private static byte[] JfifApp0 =>
        [0xFF, 0xE0, 0x00, 0x10, .. "JFIF"u8, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00];

    // The classic file with its first strip appended at its end as the strip's SOI, prefix and the rest of the strip,
    // and IFD0's first StripOffsets and StripByteCounts values pointing at it.
    private static byte[] WithFirstStripPrefixed(byte[] file, byte[] prefix)
    {
        bool little = file[0] == (byte)'I';
        uint Read(byte[] bytes, int at, int size)
        {
            uint value = 0;
            for (int i = 0; i < size; i++)
                value |= (uint)bytes[at + (little ? i : size - 1 - i)] << (8 * i);
            return value;
        }

        void Write(byte[] bytes, int at, int size, uint value)
        {
            for (int i = 0; i < size; i++)
                bytes[at + (little ? i : size - 1 - i)] = (byte)(value >> (8 * i));
        }

        int ifd = (int)Read(file, 4, 4);
        int entries = (int)Read(file, ifd, 2);
        (int At, int Size) FirstValue(ushort tag)
        {
            for (int entry = 0; entry < entries; entry++)
            {
                int at = ifd + 2 + (12 * entry);
                if (Read(file, at, 2) != tag)
                    continue;
                int size = Read(file, at + 2, 2) == 3 ? 2 : 4;
                return (size * Read(file, at + 4, 4) <= 4 ? at + 8 : (int)Read(file, at + 8, 4), size);
            }

            throw new InvalidOperationException($"IFD0 has no tag {tag}.");
        }

        (int offsetAt, int offsetSize) = FirstValue(273);
        (int countAt, int countSize) = FirstValue(279);
        int strip = (int)Read(file, offsetAt, offsetSize);
        int count = (int)Read(file, countAt, countSize);
        byte[] changed = [.. file, 0xFF, 0xD8, .. prefix, .. file[(strip + 2)..(strip + count)]];
        Write(changed, offsetAt, offsetSize, (uint)file.Length);
        Write(changed, countAt, countSize, (uint)(count + prefix.Length));
        return changed;
    }

    private static byte[] Picture(string id) => File.ReadAllBytes(TiffCorpus.PathOf(TiffCorpus.Commit, $"cases/{id}.tif"));

    // A corpus picture's colour samples in 16-bit units, whatever its delivered depth.
    private static double[] Sixteen(string id)
    {
        (PixelFormat format, byte[] pixels) = Decode(Picture(id));
        return format.SampleType switch
        {
            SampleType.UInt8 => [.. pixels.Select(p => p * 257.0)],
            SampleType.UInt16 => [.. Wide(pixels).Select(p => (double)p)],
            _ => [.. Floats(pixels).Select(f => f * 65535.0)],
        };
    }
}
