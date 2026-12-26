using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Nikon;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Nikon;

public class NikonReaderTests
{
    // Rows of ten samples in fifteen bytes and one more, the highest bit first.
    [Fact]
    public void A_byte_after_ten_samples_is_left_out()
    {
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Width = 10,
                Height = 2,
                Strips =
                [
                    [.. Hex("001 002 003 004 005 006 007 008 009 00A 00"), .. Hex("FFF 000 000 000 000 000 000 000 000 123 00")],
                ],
            }
        );

        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], frame.Row(0).ToArray());
        Assert.Equal([0xFFF, 0, 0, 0, 0, 0, 0, 0, 0, 0x123], frame.Row(1).ToArray());
    }

    // The D100 stores 3040 columns where its file states 3034; three of them have no light.
    [Fact]
    public void A_compressed_D100_has_six_columns_more_than_it_states()
    {
        const int RowBytes = 4864;
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Model = "NIKON D100",
                Width = 3034,
                Height = 2,
                Strips = [new byte[2 * RowBytes]],
            }
        );

        Assert.Equal((3040, 2), (frame.Width, frame.Height));
        Assert.Equal(new RectI(0, 0, 3037, 2), frame.Facts.ActiveArea);
    }

    [Fact]
    public void Samples_of_twelve_bits_in_one_strip_lie_in_little_endian_units_of_three_bytes()
    {
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Width = 4,
                Height = 2,
                Strips = [Hex("214365 CBEDFA 010000 001000")],
            }
        );

        Assert.Equal([0x321, 0x654, 0xDCB, 0xFAE], frame.Row(0).ToArray());
        Assert.Equal([1, 0, 0, 1], frame.Row(1).ToArray());
    }

    [Fact]
    public void Samples_of_twelve_bits_in_several_strips_lie_in_little_endian_units_of_four_bytes()
    {
        byte[] row = Hex("0102030405060708090A0B0C");
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Width = 8,
                Height = 2,
                Strips = [row, row],
            }
        );

        Assert.Equal([0x040, 0x302, 0x010, 0x807, 0x060, 0x50C, 0x0B0, 0xA09], frame.Row(0).ToArray());
        Assert.Equal(frame.Row(0).ToArray(), frame.Row(1).ToArray());
    }

    [Fact]
    public void Two_bytes_a_sample_hold_it_in_their_high_bits()
    {
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Width = 2,
                Height = 1,
                Strips = [Hex("1230 ABC0")],
            }
        );

        Assert.Equal([0x123, 0xABC], frame.Row(0).ToArray());
        Assert.Equal([4095], frame.Facts.Levels.White);
    }

    // 42 samples take 63 bytes and 100 samples of 14 bits 175; the next row starts at the next multiple of 16.
    [Theory]
    [InlineData(42, 12, 64, "214365", new[] { 0x321, 0x654, 0, 0 })]
    [InlineData(100, 14, 176, "01020304050607", new[] { 0x201, 0x100C, 0x2050, 0x1C1 })]
    public void Rows_filled_up_to_sixteen_bytes_each_start_their_units_anew(
        int width,
        int bits,
        int rowBytes,
        string start,
        int[] samples
    )
    {
        byte[] strip = new byte[2 * rowBytes];
        Hex(start).CopyTo(strip, 0);
        Hex(start).CopyTo(strip, rowBytes);
        strip[rowBytes - 1] = 0xFF;

        using RawFrame frame = Read(
            new NikonTestFile
            {
                Width = width,
                Height = 2,
                Bits = bits,
                Strips = [strip],
            }
        );

        for (int y = 0; y < 2; y++)
        {
            Assert.Equal(samples, frame.Row(y)[..4].ToArray().Select(sample => (int)sample));
            Assert.False(frame.Row(y)[4..].ContainsAnyExcept((ushort)0));
        }

        Assert.Equal([(1 << bits) - 1], frame.Facts.Levels.White);
    }

    [Theory]
    [InlineData("NIKON D1H", 12, false, "123456 789ABC", new[] { 0x123, 0x456, 0x789, 0xABC })]
    [InlineData("NIKON D810", 12, false, "214365 CBEDFA", new[] { 0x321, 0x654, 0xDCB, 0xFAE })]
    [InlineData("COOLPIX P1000", 12, false, "01020304 05060708 00000000", new[] { 0x040, 0x302, 0x010, 0x807 })]
    [InlineData("NIKON D3", 14, false, "3FFF 0001 0002 0003", new[] { 0x3FFF, 1, 2, 3 })]
    [InlineData("NIKON D3", 14, true, "FF3F 0100 0200 0300", new[] { 0x3FFF, 1, 2, 3 })]
    [InlineData("NIKON D3", 14, true, "FFFC 0010 0080 03", new[] { 0x3FFF, 1, 2, 3 })]
    [InlineData("COOLPIX A1000", 12, true, "2901 A401 9500 AE00", new[] { 0x129, 0x1A4, 0x095, 0x0AE })]
    public void Uncompressed_samples_lie_as_their_camera_writes_them(
        string model,
        int bits,
        bool little,
        string bytes,
        int[] samples
    )
    {
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Model = model,
                Width = 4,
                Height = 1,
                Bits = bits,
                Compression = 1,
                Little = little,
                Strips = [Hex(bytes)],
            }
        );

        Assert.Equal(samples, frame.Row(0).ToArray().Select(sample => (int)sample));
    }

    // The first bytes of a row and the first samples.
    [Theory]
    [InlineData("COOLPIX P340", 4032, 1, 1.5, "123456 789ABC", new[] { 0x123, 0x456, 0x789, 0xABC }, 4095)]
    [InlineData("COOLPIX P340", 4032, 34713, 1.5, "123456 789ABC", new[] { 0x123, 0x456, 0x789, 0xABC }, 4095)]
    [InlineData("COOLPIX P1000", 4640, 34713, 1.5, "01020304 05060708", new[] { 0x040, 0x302, 0x010, 0x807 }, 4095)]
    [InlineData("COOLPIX P330", 4032, 34713, 2, "1230 ABC0", new[] { 0x123, 0xABC }, 4095)]
    [InlineData("COOLPIX P7700", 4032, 34713, 2, "1230 ABC0", new[] { 0x1230, 0xABC0 }, 65504)]
    [InlineData("COOLPIX P7800", 4032, 34713, 2, "1230 ABC0", new[] { 0x1230, 0xABC0 }, 65504)]
    public void The_COOLPIX_cameras_of_4032_columns_have_forms_of_their_own(
        string model,
        int width,
        int compression,
        double sampleBytes,
        string start,
        int[] samples,
        int white
    )
    {
        byte[] row = new byte[(int)(width * sampleBytes)];
        Hex(start).CopyTo(row, 0);
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Model = model,
                Width = width,
                Height = 1,
                Compression = compression,
                Pattern = [2, 1, 1, 0],
                Strips = [row],
            }
        );

        Assert.Equal(samples, frame.Row(0)[..samples.Length].ToArray().Select(sample => (int)sample));
        Assert.Equal([(double)white], frame.Facts.Levels.White);

        // The others' files state a wrong pattern.
        Assert.Equal(width == 4032 ? [2, 1, 1, 0] : [0, 1, 1, 2], frame.Facts.Mosaic!.Colors.Select(color => (int)color));
    }

    // Ten bytes hold the code of no difference, 11110, for the sixteen samples of two rows; the zeros after them are codes that
    // lead below 0.
    [Fact]
    public void The_rows_after_the_lit_ones_are_not_decoded()
    {
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Model = "NIKON 1 V1",
                Width = 8,
                Height = 4,
                Strips = [Hex("F7BDEF7BDE F7BDEF7BDE 00000000000000000000")],
            }.Note(0x96, 7, "4630 1000100010001000")
        );

        Assert.Equal(Enumerable.Repeat((ushort)16, 16), (ushort[])[.. frame.Row(0), .. frame.Row(1)]);
        Assert.Equal(new ushort[16], (ushort[])[.. frame.Row(2), .. frame.Row(3)]);
    }

    // Two rows in the first code and two in the one after the split, with each of its codes, numbers beyond both ends of the
    // curve and differences whose lowest bits are not stored. The samples are those of dcraw's nikon_load_raw.
    [Theory]
    [InlineData(
        12,
        "CF337FD47F9EBE42FBA95FFB4CFCFC977FB7B9D4CFCBFEFF49FE1FFE34F7ECC693463CA9F5DFE867ECF9CFE46157E7EFC7FAD27EFCBCFFC70169FDFED4945025BF8A3C38FFE6FBFDE9F1FEE79D7FDC5D167FDFF3A9FFF16A",
        new[]
        {
            1981,
            1976,
            2308,
            1843,
            2119,
            2077,
            2130,
            2921,
            1871,
            2967,
            2762,
            3025,
            2813,
            3025,
            2828,
            3280,
            2037,
            1152,
            1834,
            1152,
            2242,
            1225,
            2239,
            1218,
            2239,
            1228,
            2246,
            1242,
            2783,
            1449,
            2840,
            1078,
            2321,
            1975,
            2322,
            1972,
            3766,
            1973,
            3764,
            2177,
            565,
            2218,
            565,
            3918,
            506,
            3796,
            870,
            3795,
            2597,
            1138,
            2573,
            0,
            2573,
            0,
            2570,
            1840,
            2581,
            1840,
            2568,
            1848,
            2607,
            1848,
            387,
            4077,
        }
    )]
    [InlineData(
        14,
        "577E54BCD50F9FF42B8CABBFB4CFD87FB7B4EB337FA2C10A93FE1FFFF760FFD34DC64A5FFF17E7EE3F60FFFD983E7FC6E2FB96A7F4FFC617577FDF97F0A73FF512FF8FFBFEFDA4DEF47AF76B6FF3FEFF340B33E3FF7F7FFDEEDFB7FEFFF318FF1FFD8DF0",
        new[]
        {
            8238,
            7507,
            8237,
            7157,
            8236,
            11427,
            8261,
            11473,
            9950,
            11473,
            9944,
            13255,
            10061,
            13357,
            12285,
            13299,
            8148,
            6400,
            15703,
            8870,
            15700,
            8874,
            15492,
            2212,
            15492,
            2209,
            16267,
            13666,
            16266,
            7237,
            16266,
            7235,
            6854,
            7511,
            222,
            10503,
            223,
            10493,
            216,
            10095,
            5411,
            10092,
            5411,
            10092,
            5417,
            10712,
            5478,
            10579,
            8177,
            6106,
            8176,
            6106,
            8175,
            6170,
            8481,
            6158,
            8482,
            6165,
            16383,
            6178,
            16383,
            15955,
            16383,
            5939,
        }
    )]
    public void The_rows_from_the_split_on_have_codes_of_their_own(int bits, string stream, int[] samples)
    {
        const int Width = 16;
        const int SplitPlace = 562;
        const int Steps = 256;
        ushort start = (ushort)(1 << (bits - 1));
        ushort[] fields =
        [
            0x2044,
            .. Enumerable.Repeat(start, 4),
            Steps + 1,
            .. Enumerable.Range(0, Steps + 1).Select(step => (ushort)(step << (bits - 8))),
        ];
        byte[] entry = new byte[SplitPlace + 2];
        MemoryMarshal.AsBytes(fields.AsSpan()).CopyTo(entry);
        entry[SplitPlace] = 2;

        using RawFrame frame = Read(
            new NikonTestFile
            {
                Width = Width,
                Height = 4,
                Bits = bits,
                Strips = [Hex(stream)],
            }.Note(0x96, 7, Convert.ToHexString(entry))
        );

        for (int y = 0; y < 4; y++)
            Assert.Equal(samples[(y * Width)..((y + 1) * Width)], frame.Row(y).ToArray().Select(sample => (int)sample));
    }

    [Theory]
    [InlineData(1, 256, 61442)]
    [InlineData(1, 61441, 257)]
    [InlineData(34713, 256, 61442)]
    [InlineData(34713, 61441, 257)]
    public void A_picture_without_a_width_or_a_height_fails_with_a_format_exception(int compression, int width, int height)
    {
        using IByteSource source = Source(
            new NikonTestFile
            {
                WidthTag = (ushort)width,
                HeightTag = (ushort)height,
                Width = 100,
                Height = 100,
                Compression = compression,
                Strips = [new byte[20_000]],
            }.Build()
        );

        Assert.Throws<MalformedFileException>(() => new NikonReader().ReadFrame(source, Context()));
        Assert.Throws<MalformedFileException>(() => new NikonReader().ReadSize(source, Context()));
    }

    [Fact]
    public void The_first_COOLPIX_cameras_store_the_even_rows_first()
    {
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Model = "E5700",
                Width = 2,
                Height = 3,
                Compression = 1,
                Strips = [Hex("123456 789ABC DEF012")],
            }
        );

        Assert.Equal([0x123, 0x456], frame.Row(0).ToArray());
        Assert.Equal([0xDEF, 0x012], frame.Row(1).ToArray());
        Assert.Equal([0x789, 0xABC], frame.Row(2).ToArray());
    }

    // The camera has balanced the colours of its small raw: whatever the note states, no gain is left to apply.
    [Fact]
    public void The_small_raw_has_three_channels_in_the_colours_of_sRGB()
    {
        NikonTestFile file = new NikonTestFile
        {
            Model = "NIKON D4S",
            Width = 100,
            Height = 2,
            Strips =
            [
                [.. Enumerable.Repeat(Hex("F50900000880"), 100).SelectMany(pair => pair)],
            ],
        }.Note(0x0C, 5, "4202000000010000 4301000000010000 0001000000010000 0001000000010000");
        using IByteSource source = Source(file.Build());
        var reader = new NikonReader();

        Assert.Equal(new SizeI(100, 2), reader.ReadSize(source, Context()));
        RawCameraColor color = reader.ReadColor(source, Context());
        Assert.Equal([1f, 1, 1, 0], color.CamMul);
        Assert.Equal([1f, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], color.RgbCam);

        if (!HasLaterRows)
        {
            var refusal = Assert.Throws<UnsupportedFormatException>(() => reader.ReadFrame(source, Context()));
            Assert.Contains("small raw", refusal.Message, StringComparison.Ordinal);
            return;
        }

        // Luma of 2549 and 0 for the two pixels of each pair, without chroma. The camera's curve ends at 16287.
        using RawFrame frame = reader.ReadFrame(source, Context());
        ushort[] row = [.. Enumerable.Repeat<ushort[]>([16287, 16287, 16287, 0, 0, 0], 50).SelectMany(pair => pair)];
        Assert.Equal(3, frame.Channels);
        Assert.Equal(row, frame.Row(0).ToArray());
        Assert.Equal(row, frame.Row(1).ToArray());
    }

    [Theory]
    [InlineData("FF10FF50 00000000", 12, 1, 34713, "High Efficiency")]
    [InlineData("00000000 00000000", 14, 3, 34713, "NEFX")]
    [InlineData("00000000 00000000", 10, 1, 34713, "10 bits")]
    [InlineData("00000000 00000000", 10, 1, 1, "10 bits")]
    [InlineData("00000000 00000000", 12, 1, 7, "TIFF compression 7")]
    public void A_form_that_is_not_read_is_refused_by_name(string strip, int bits, int samples, int compression, string named)
    {
        var file = new NikonTestFile
        {
            Width = 6,
            Height = 6,
            Bits = bits,
            Samples = samples,
            Compression = compression,
            Strips = [Hex(strip)],
        };

        AssertRefused(file, named);
    }

    [Fact]
    public void A_compression_with_an_unknown_mark_is_refused_by_name() =>
        AssertRefused(Compressed("4430 0000000000000000 0000"), "44 30");

    // The code 00 stands for five bits, and five of 0 for 31 less than the 16 the note predicts.
    [Fact]
    public void A_number_out_of_the_curves_range_fails_with_a_format_exception()
    {
        using IByteSource source = Source(Compressed("4630 1000100010001000").Build());

        Assert.Throws<MalformedFileException>(() => new NikonReader().ReadFrame(source, Context()));
    }

    [Fact]
    public void A_picture_of_three_colours_a_pixel_is_refused_by_name()
    {
        // 40 columns of 42 bits a pixel, filled up to a multiple of 16 bytes.
        var file = new NikonTestFile
        {
            Width = 40,
            Height = 2,
            Bits = 14,
            Strips = [new byte[2 * 224]],
        };

        AssertRefused(file, "NEFX");
    }

    [Fact]
    public void Strips_with_a_gap_between_them_are_refused()
    {
        byte[] file = new NikonTestFile
        {
            Width = 8,
            Height = 2,
            Strips = [new byte[12], new byte[10]],
        }.Build();

        // The first strip's length lies behind both offsets in the entry; one byte less leaves a gap.
        int length = file.AsSpan().LastIndexOf(Hex("0C000000 0A000000"));
        file[length] = 11;
        using IByteSource source = Source(file);

        Assert.Contains(
            "follow each other",
            Assert.Throws<UnsupportedFormatException>(() => new NikonReader().ReadSize(source, Context())).Message
        );
    }

    [Fact]
    public void A_sensor_of_other_colours_is_refused()
    {
        var file = new NikonTestFile
        {
            Width = 2,
            Height = 1,
            Pattern = [0, 1, 3, 2],
            Strips = [Hex("1230 ABC0")],
        };

        AssertRefused(file, "0, 1, 3, 2");
    }

    [Theory]
    [InlineData("NIKON TEST", 12, 34713)]
    [InlineData("NIKON TEST", 12, 1)]
    [InlineData("NIKON TEST", 14, 1)]
    [InlineData("NIKON TEST", 16, 1)]
    [InlineData("E5700", 12, 1)]
    public void Too_few_bytes_for_the_picture_fail_before_it_is_rented(string model, int bits, int compression)
    {
        using IByteSource source = Source(
            new NikonTestFile
            {
                Model = model,
                Width = 8000,
                Height = 5000,
                Bits = bits,
                Compression = compression,
                Strips = [new byte[1000]],
            }
                .Note(0x96, 7, "4630 0008000800080008 0000")
                .Build()
        );
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<MalformedFileException>(() => new NikonReader().ReadFrame(source, Context()));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, 100_000);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(34713)]
    public void A_picture_of_60000_by_60000_is_refused_before_it_is_rented(int compression)
    {
        using IByteSource source = Source(
            new NikonTestFile
            {
                Width = 60_000,
                Height = 60_000,
                Compression = compression,
                Strips = [new byte[1000]],
            }.Build()
        );
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => new NikonReader().ReadFrame(source, Context()));
            Assert.Throws<ImageLimitExceededException>(() => new NikonReader().ReadSize(source, Context()));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 0, 100_000);
    }

    [Theory]
    [InlineData("NIKON D3", 0x2, 0, 96, 100)]
    [InlineData("NIKON D3000", 0, 0, 96, 97)]
    [InlineData("NIKON D2H", 6, 0, 86, 100)]
    [InlineData("NIKON D200", 1, 0, 96, 100)]
    [InlineData("NIKON D70s", 0, 0, 99, 100)]
    [InlineData("NIKON D700", 2, 0, 96, 100)]
    [InlineData("NIKON D500", 0, 0, 100, 100)]
    [InlineData("NIKON D6", 0, 0, 100, 100)]
    [InlineData("NIKON 1 V1", 0, 0, 100, 98)]
    [InlineData("NIKON D1X", 0, 0, 96, 100)]
    [InlineData("NIKON D3100", 6, 0, 72, 100)]
    [InlineData("NIKON D5000", 0, 0, 58, 100)]
    [InlineData("NIKON D90", 0, 0, 58, 100)]
    [InlineData("NIKON D5100", 0, 0, 56, 100)]
    [InlineData("NIKON D7000", 0, 0, 56, 100)]
    [InlineData("COOLPIX A", 0, 0, 56, 100)]
    [InlineData("NIKON D3200", 0, 0, 54, 100)]
    [InlineData("NIKON D610", 0, 0, 54, 100)]
    [InlineData("NIKON D800E", 0, 0, 54, 100)]
    [InlineData("NIKON D4", 2, 0, 48, 100)]
    [InlineData("NIKON Df", 2, 0, 48, 100)]
    [InlineData("NIKON D2X", 0, 0, 92, 100)]
    [InlineData("NIKON D300S", 0, 0, 68, 100)]
    public void The_lit_part_goes_by_the_model(string model, int left, int top, int width, int height)
    {
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Model = model,
                Width = 100,
                Height = 100,
                Strips = [new byte[20_000]],
            }
        );

        Assert.Equal(new RectI(left, top, width, height), frame.Facts.ActiveArea);
        Assert.Equal(new RectI(0, 0, width, height), frame.Facts.Crop);
    }

    [Fact]
    public void The_D2Xs_faster_mode_has_more_columns_without_light() =>
        Assert.Equal(new RectI(0, 0, 3232, 100), NikonArea.Read("D2X", 3264, 100, 0));

    // The note counts the camera's crop from the stored picture, the frame's facts from the lit part.
    [Fact]
    public void The_crop_counts_from_the_lit_part()
    {
        using RawFrame frame = Read(
            new NikonTestFile
            {
                Model = "NIKON D3",
                Width = 100,
                Height = 100,
                Strips = [new byte[20_000]],
            }.Note(0x45, 3, "0A00 0400 5000 3C00")
        );

        Assert.Equal(new RectI(8, 4, 80, 60), frame.Facts.Crop);
    }

    [Theory]
    [InlineData("NIKON D6", 12, "F003 F003 F003 F403", new[] { 252, 252, 252, 253 })]
    [InlineData("NIKON D6", 14, "F003 F003 F003 F403", new[] { 1008, 1008, 1008, 1012 })]
    [InlineData("COOLPIX A", 12, "C800 C800 C800 C800", new[] { 200, 200, 200, 200 })]
    public void Black_is_stated_in_14_bits_by_the_place_in_the_pattern(string model, int bits, string stated, int[] black)
    {
        FileLevels levels = NikonLevels.Read(Note(NoteOnly().Note(0x3D, 3, stated)), VendorTiff.Name("NIKON", model).Model, bits);

        Assert.Equal(black, levels.Black);
    }

    [Theory]
    [InlineData("4E525720 30313034", new[] { 200, 200, 200, 200 })]
    [InlineData("4E525720 30313030", new int[0])]
    public void A_COOLPIX_states_black_among_its_balances(string signature, int[] black)
    {
        string entry = signature + new string('0', 48) + "C800";
        FileLevels levels = NikonLevels.Read(Note(NoteOnly().Note(0x14, 7, entry)), "COOLPIX P1000", 12);

        Assert.Equal(black, levels.Black);
    }

    // The levels of 12 bits, 200 and 4094, in words whose low four bits are empty. dcraw's table has the 200 itself.
    [Theory]
    [InlineData("COOLPIX P7700", null, 3200)]
    [InlineData("COOLPIX P7800", null, 3200)]
    [InlineData("COOLPIX P7700", "0000 0000 0000 0000", 3200)]
    [InlineData("COOLPIX P7700", "E010 E010 E010 E010", 4320)]
    public void The_levels_of_whole_words_count_in_the_word(string model, string? stated, int black)
    {
        MakerNote? note = stated is null ? null : Note(NoteOnly().Note(0x3D, 3, stated));
        FileLevels file = NikonLevels.Read(note, model, 16);
        RawLevels levels = VendorFacts.Levels("Nikon", model, file);

        Assert.Equal([black, black, black, black], file.Black);
        Assert.Equal([black, black, black, black], levels.Black);
        Assert.Equal([65504.0], levels.White);
    }

    // dcraw's table has 15879 for the D600, which writes 14 or 12 bits.
    [Theory]
    [InlineData(14, 15879)]
    [InlineData(12, 4095)]
    public void A_white_level_of_the_table_in_14_bits_does_not_count_for_12(int bits, int white) =>
        Assert.Equal([(double)white], VendorFacts.Levels("Nikon", "D600", NikonLevels.Read(null, "D600", bits)).White);

    // Red and blue over green. The last two hold 500, 256, 257 and 400, encrypted by dcraw's rule in another program.
    [Theory]
    [InlineData("0100", 0xE8 / 256.0, 0x70 / 256.0, 68, "E800 7000 0001 0001")]
    [InlineData("0102", 1.5, 1.25, 6, "8001 0001 0001 4001")]
    [InlineData("0103", 1.5, 1.25, 16, "8001 0001 4001 0001")]
    [InlineData("0204", 500 / 256.0, 400 / 256.0, 280, "C7FA409905 84E2BA733F1D0C8129", "1234567", "E8030000")]
    [InlineData("0205", 500 / 256.0, 400 / 256.0, 0, "C7FA409905 8416BB733E1C0D1128 A68EDF43B9404D8D", "1234567", "E8030000")]
    public void A_color_balance_is_read_by_its_version(
        string version,
        double red,
        double blue,
        int skipped,
        string values,
        string serial = "",
        string count = ""
    )
    {
        NikonTestFile file = NoteOnly()
            .Note(0x97, 7, Convert.ToHexString(Encoding.ASCII.GetBytes(version)) + new string('0', 2 * skipped) + values);
        if (serial.Length != 0)
            file.Note(0x1D, 2, Convert.ToHexString(Encoding.ASCII.GetBytes(serial)) + "00").Note(0xA7, 4, count);

        AssertGains(red, blue, NikonGains.Read(Note(file), "D200"));
    }

    [Fact]
    public void The_D3s_own_color_balance_is_decrypted()
    {
        NikonTestFile file = NoteOnly(little: false)
            .Note(0x1D, 2, "32303134353639 00")
            .Note(0x97, 7, "30323039" + new string('0', 560) + "D0076598BCD1D7CEB68F5814C1EDEA1DDB3B")
            .Note(0xA7, 4, "0001255A");

        Assert.Equal([432.0, 256, 375], NikonGains.Read(Note(file), "D3"));
    }

    [Fact]
    public void A_COOLPIX_states_its_balance_in_one_of_three_forms()
    {
        const string Gains = "9E010000 00020000 00020000 A4010000";
        AssertGains(414 / 256.0, 420 / 256.0, Coolpix("4E525720 30313034" + new string('0', 96) + Gains));
        AssertGains(414 / 256.0, 420 / 256.0, Coolpix("4E525720 30313030" + new string('0', 3096) + Gains));
        AssertGains(1.5, 1.25, Coolpix(new string('0', 2496) + "0180 0140" + new string('0', 2616)));

        static double[] Coolpix(string entry) => NikonGains.Read(Note(NoteOnly().Note(0x14, 7, entry)), "COOLPIX P1000");
    }

    // The D1 states 1.5 and 1.25; dcraw multiplies them by 256/527 and 256/317.
    [Theory]
    [InlineData("D2X", 1.5, 1.25)]
    [InlineData("D1", 0.728653, 1.009464)]
    public void Four_fractions_are_red_blue_and_two_greens(string model, double red, double blue)
    {
        const string Ratios = "8001000000010000 4001000000010000 0001000000010000 0001000000010000";
        MakerNote note = Note(NoteOnly().Note(0x0C, 5, Ratios));

        AssertGains(red, blue, NikonGains.Read(note, model));
    }

    [Fact]
    public void A_balance_with_a_zero_is_none()
    {
        const string Ratios = "0000000000010000 4001000000010000 0001000000010000 0001000000010000";

        Assert.Empty(NikonGains.Read(Note(NoteOnly().Note(0x0C, 5, Ratios)), "D2X"));
    }

    // The JPEG lies in the note, behind the directory that names it: 24 columns and 16 rows.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_preview_that_the_note_names_is_listed_once(bool isInDirectoryToo)
    {
        const string Jpeg = "FFD8 FFC0 000B 08 0010 0018 01 011100 FFD9";
        const string Preview = "0200 0102 0400 01000000 44000000 0202 0400 01000000 11000000 00000000";
        byte[] file = Build(isInDirectoryToo ? (0, 17) : null);
        int place = file.AsSpan().IndexOf(Hex(Jpeg));
        if (isInDirectoryToo)
            file = Build((place, 17));

        using IByteSource source = Source(file);

        RawPreview preview = Assert.Single(new NikonReader().ReadPreviews(source, Context()));
        Assert.Equal((RawPreviewKind.Jpeg, (long)place, 17L), (preview.Kind, preview.Offset, preview.Length));

        // A directory's preview has the size the directory states, and this one states none.
        Assert.Equal(isInDirectoryToo ? (0, 0) : (24, 16), (preview.Width, preview.Height));

        // The note's directory has two entries, so that their data start at 38 and the JPEG at 68.
        static byte[] Build((int, int)? preview) =>
            new NikonTestFile
            {
                Width = 1,
                Height = 1,
                Preview = preview,
                Strips =
                [
                    [0],
                ],
            }
                .Note(0x11, 4, "26000000")
                .Note(0xFE, 7, Preview + Jpeg)
                .Build();
    }

    // Whether this build has the files that come from LibRaw: the rows that only its table has, and the decoder.
    private static bool HasLaterRows => CameraTable.TryFind("Nikon", "Z 8", out _);

    private static NikonTestFile NoteOnly(bool little = true) =>
        new()
        {
            Width = 1,
            Height = 1,
            Little = little,
            Strips =
            [
                [0],
            ],
        };

    private static NikonTestFile Compressed(string curve) =>
        new NikonTestFile
        {
            Width = 6,
            Height = 6,
            Strips = [new byte[20]],
        }.Note(0x96, 7, curve);

    private static void AssertGains(double red, double blue, double[] gains)
    {
        Assert.Equal(3, gains.Length);
        Assert.Equal(red, gains[0] / gains[1], 1e-5);
        Assert.Equal(blue, gains[2] / gains[1], 1e-5);
    }

    private static void AssertRefused(NikonTestFile file, string named)
    {
        using IByteSource source = Source(file.Build());
        var failure = Assert.Throws<UnsupportedFormatException>(() => new NikonReader().ReadFrame(source, Context()));
        Assert.Contains(named, failure.Message);
    }

    private static MakerNote Note(NikonTestFile file) => VendorTiff.Open(Source(file.Build()), 0, Context()).OpenMakerNote()!;

    private static RawFrame Read(NikonTestFile file)
    {
        using IByteSource source = Source(file.Build());
        return new NikonReader().ReadFrame(source, Context());
    }
}
