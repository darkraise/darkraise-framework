using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Compression;

public class LosslessJpegReaderTests
{
    // Two units a row of Y0 Y1 Cb Cr. Each luma sample is predicted from the one before it, across units too, and the
    // row's first from the first of the row above; each chroma sample from its own in the unit before, or above.
    [Fact]
    public void Canon_units_of_two_luma_samples_chain_their_luma()
    {
        LosslessJpegStream stream = new LosslessJpegStream
        {
            Width = 4,
            Height = 2,
            Components = 3,
            FirstFactors = 0x21,
        }
            .Units(2, 4, 3, -1, 5, -2, 2, 0, 1, 4)
            .Units(2, 4, -4, 1, 0, 1, 7, -7, -3, 2);

        using LosslessJpegReader reader = Open(stream);

        Assert.Equal((2, 2, 4, 2), (reader.Width, reader.Height, reader.SamplesPerUnit, reader.LumaSamples));
        Assert.Equal([131, 130, 133, 126, 132, 132, 134, 130], ReadRow(reader));
        Assert.Equal([127, 128, 133, 127, 135, 128, 130, 129], ReadRow(reader));
    }

    [Fact]
    public void Canon_units_of_four_luma_samples_chain_their_luma()
    {
        LosslessJpegStream stream = new LosslessJpegStream
        {
            Width = 4,
            Height = 3,
            Components = 3,
            FirstFactors = 0x22,
        }
            .Units(4, 6, 1, 1, -2, 3, 10, -10, -1, 0, 5, -5, -8, 2)
            .Units(4, 6, 1, 2, -3, 0, -1, 2, 1, 1, 1, 1, 3, -20);

        using LosslessJpegReader reader = Open(stream);

        Assert.Equal((2, 2, 6, 4), (reader.Width, reader.Height, reader.SamplesPerUnit, reader.LumaSamples));
        Assert.Equal([129, 130, 128, 131, 138, 118, 130, 130, 135, 130, 130, 120], ReadRow(reader));
        Assert.Equal([130, 132, 129, 129, 137, 120, 130, 131, 132, 133, 140, 100], ReadRow(reader));
    }

    // 32768 + 32768 is 0 in 16 bits.
    [Fact]
    public void Category_16_is_a_difference_of_32768_without_bits()
    {
        LosslessJpegStream stream = new LosslessJpegStream
        {
            Width = 3,
            Height = 1,
            Precision = 16,
        }
            .Put(16, 5)
            .Difference(0, 5)
            .Difference(0, 0);

        using LosslessJpegReader reader = Open(stream);

        Assert.Equal([0, 5, 5], ReadRow(reader));
    }

    // 0x8001 is +32769 and 0x7FFF is 0x7FFF - 65535.
    [Fact]
    public void Category_16_of_an_early_file_has_sixteen_bits()
    {
        LosslessJpegStream stream = new LosslessJpegStream
        {
            Width = 3,
            Height = 1,
            Precision = 16,
        }
            .Put(16, 5)
            .Put(0x8001, 16)
            .Difference(0, 5)
            .Put(16, 5)
            .Put(0x7FFF, 16);

        using LosslessJpegReader reader = Open(stream, category16HasBits: true);

        Assert.Equal([1, 6, 32774], ReadRow(reader));
    }

    // One code of each length: category n is n ones and a zero, so 13 has 14 bits. The last table has a code of ones only.
    [Fact]
    public void Codes_of_every_length_are_found()
    {
        byte[] categories = [.. Enumerable.Range(0, 16).Select(value => (byte)value)];
        LosslessJpegStream stream = new LosslessJpegStream
        {
            Width = 3,
            Height = 1,
            Precision = 16,
            Components = 2,
            HuffmanTables =
            [
                .. LosslessJpegStream.Table(0, [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1], categories),
                .. LosslessJpegStream.Table(1, [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [0, 1]),
            ],
        }
            .Put(0x3FFE, 14)
            .Put(4096, 13)
            .Put(3, 2)
            .Put(0xFFFE, 16)
            .Put(0, 15)
            .Put(0, 1)
            .Put(0x7FE, 11)
            .Put(1023, 10)
            .Put(2, 2);

        using LosslessJpegReader reader = Open(stream);

        Assert.Equal([36864, 32769, 4097, 32769, 5120, 32768], ReadRow(reader));
    }

    [Fact]
    public void A_point_transform_lowers_the_precision()
    {
        LosslessJpegStream stream = new LosslessJpegStream
        {
            Width = 2,
            Height = 1,
            Precision = 14,
            Transform = 2,
        }.Units(1, 1, 1, -1);

        using LosslessJpegReader reader = Open(stream);

        Assert.Equal(12, reader.Precision);
        Assert.Equal([2049, 2048], ReadRow(reader));
    }

    // Several windows of random differences, whose sums a loop here gives.
    [Fact]
    public void A_long_stream_is_read_through_one_window_and_one_row()
    {
        const int width = 3000;
        const int height = 40;
        var stream = new LosslessJpegStream
        {
            Width = width,
            Height = height,
            Precision = 15,
        };
        var random = new Random(5);
        var expected = new int[width * height];
        for (int i = 0; i < expected.Length; i++)
        {
            expected[i] = random.Next(1 << 15);
            int guess =
                i == 0 ? 1 << 14
                : i % width == 0 ? expected[i - width]
                : expected[i - 1];
            stream.Difference(0, expected[i] - guess);
        }

        byte[] data = stream.ToArray();
        Assert.True(data.Length > 3 * LosslessJpegReader.WindowBytes, $"{data.Length} bytes");
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            using LosslessJpegReader reader = Open(data);
            for (int y = 0; y < height; y++)
                Assert.Equal(expected[(y * width)..((y + 1) * width)], ReadRow(reader));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal(LosslessJpegReader.WindowBytes + 2 * width, requested);
    }

    [Fact]
    public void A_marker_inside_a_row_ends_the_data()
    {
        LosslessJpegStream stream = new LosslessJpegStream { Width = 40, Height = 1 }
            .Units(1, 1, [.. Enumerable.Repeat(1, 20)])
            .Marker(0xD0)
            .Units(1, 1, [.. Enumerable.Repeat(1, 40)]);

        using LosslessJpegReader reader = Open(stream);

        Assert.Throws<MalformedFileException>(() => ReadRow(reader));
    }

    [Fact]
    public void Only_a_restart_marker_starts_the_next_interval()
    {
        LosslessJpegStream stream = new LosslessJpegStream
        {
            Width = 2,
            Height = 2,
            Interval = 2,
        }
            .Units(1, 1, 1, 1)
            .Marker(0xFE)
            .Units(1, 1, 1, 1);

        using LosslessJpegReader reader = Open(stream);

        Assert.Equal([129, 130], ReadRow(reader));
        Assert.Throws<MalformedFileException>(() => ReadRow(reader));
    }

    // dng_validate and LibRaw read a stream whose header states too low a precision in the same way.
    [Fact]
    public void A_sample_past_the_precision_is_kept()
    {
        LosslessJpegStream stream = new LosslessJpegStream { Width = 3, Height = 1 }.Units(1, 1, 100, 100, 10000);

        using LosslessJpegReader reader = Open(stream);

        Assert.Equal([228, 328, 10328], ReadRow(reader));
    }

    [Fact]
    public void A_category_past_16_is_damage_only_when_used()
    {
        byte[] tables = LosslessJpegStream.Table(0, [0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [0, 1, 17]);
        LosslessJpegStream good = new LosslessJpegStream
        {
            Width = 1,
            Height = 1,
            HuffmanTables = tables,
        }
            .Put(1, 2)
            .Put(1, 1);
        LosslessJpegStream bad = new LosslessJpegStream
        {
            Width = 1,
            Height = 1,
            HuffmanTables = tables,
        }
            .Put(2, 2)
            .Put(0, 17);

        using (LosslessJpegReader reader = Open(good))
            Assert.Equal([129], ReadRow(reader));
        using (LosslessJpegReader reader = Open(bad))
            Assert.Throws<MalformedFileException>(() => ReadRow(reader));
    }

    public static TheoryData<string> Headers =>
        [
            "no width",
            "no height",
            "17 bits",
            "restart inside a row",
            "predictor 0",
            "predictor 8",
            "all bits dropped",
            "no table",
        ];

    [Theory]
    [MemberData(nameof(Headers))]
    public void A_damaged_header_is_refused(string what)
    {
        var stream = new LosslessJpegStream
        {
            Width = what == "no width" ? 0 : 4,
            Height = what == "no height" ? 0 : 4,
            Precision = what == "17 bits" ? (byte)17 : (byte)8,
            Interval = what == "restart inside a row" ? 6 : 0,
            Predictor = what switch
            {
                "predictor 0" => 0,
                "predictor 8" => 8,
                _ => 1,
            },
            Transform = what == "all bits dropped" ? (byte)8 : (byte)0,
            Tables = what == "no table" ? [2] : [0],
        };

        Assert.Throws<MalformedFileException>(() => Open(stream));
    }

    public static TheoryData<string> Damages => [.. s_damages.Keys];

    // A sound stream of 2x1 samples is an SOI marker, the two Huffman tables, the frame, the scan's header and its data.
    private static readonly byte[] s_soi = [0xFF, 0xD8];
    private static readonly byte[] s_tables =
    [
        .. LosslessJpegStream.Table(0, [1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [0, 1]),
    ];
    private static readonly byte[] s_frame = [0xFF, 0xC3, 0, 11, 8, 0, 1, 0, 2, 1, 1, 0x11, 0];
    private static readonly byte[] s_scan = [0xFF, 0xDA, 0, 8, 1, 1, 0, 1, 0, 0, 0x3F];

    private static readonly Dictionary<string, byte[]> s_damages = new()
    {
        ["no SOI marker"] = [0xFF, 0xE0, .. s_tables, .. s_frame, .. s_scan],
        ["an end before its scan"] = [.. s_soi, .. s_tables, .. s_frame, 0xFF, 0xD9, .. s_scan],
        ["a restart marker before its scan"] = [.. s_soi, 0xFF, 0xD0, .. s_tables, .. s_frame, .. s_scan],
        ["a second SOI marker"] = [.. s_soi, .. s_soi, .. s_tables, .. s_frame, .. s_scan],
        ["a segment of one byte"] = [.. s_soi, 0xFF, 0xFE, 0, 1, .. s_tables, .. s_frame, .. s_scan],
        ["two frames"] = [.. s_soi, .. s_tables, .. s_frame, .. s_frame, .. s_scan],
        ["a scan before its frame"] = [.. s_soi, .. s_tables, .. s_scan, .. s_frame],
        ["a restart interval without a value"] = [.. s_soi, 0xFF, 0xDD, 0, 2, .. s_tables, .. s_frame, .. s_scan],
        ["a table longer than its segment"] = [.. s_soi, 0xFF, 0xC4, 0, 20, .. s_tables.AsSpan(4), .. s_frame, .. s_scan],
        ["three codes of one bit"] =
        [
            .. s_soi,
            .. LosslessJpegStream.Table(0, [3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [0, 1, 2]),
            .. s_frame,
            .. s_scan,
        ],
        ["a frame header of seven bytes"] = [.. s_soi, .. s_tables, 0xFF, 0xC3, 0, 7, 8, 0, 1, 0, 2, .. s_scan],
        ["a frame without its component"] = [.. s_soi, .. s_tables, 0xFF, 0xC3, 0, 8, 8, 0, 1, 0, 2, 1, .. s_scan],
        ["an empty scan header"] = [.. s_soi, .. s_tables, .. s_frame, 0xFF, 0xDA, 0, 2, 0x3F],
        ["a scan header without its predictor"] = [.. s_soi, .. s_tables, .. s_frame, 0xFF, 0xDA, 0, 5, 1, 1, 0, 0x3F],
        ["an end inside its frame header"] = [.. s_soi, .. s_tables, .. s_frame.AsSpan(0, 7)],
    };

    [Theory]
    [MemberData(nameof(Damages))]
    public void A_stream_with_a_damaged_segment_is_refused(string damage)
    {
        using (LosslessJpegReader sound = Open([.. s_soi, .. s_tables, .. s_frame, .. s_scan, 0xFF, 0xD9]))
            Assert.Equal([128, 128], ReadRow(sound));

        Assert.Throws<MalformedFileException>(() => Open(s_damages[damage]));
    }

    [Fact]
    public void A_scan_of_a_part_of_the_components_is_refused()
    {
        byte[] frame = [0xFF, 0xC3, 0, 14, 8, 0, 1, 0, 2, 2, 1, 0x11, 0, 2, 0x11, 0];

        Assert.Throws<UnsupportedFormatException>(() => Open([.. s_soi, .. s_tables, .. frame, .. s_scan]));
    }

    [Theory]
    [InlineData(0xC1, 1, 0x11, 1)]
    [InlineData(0xCB, 1, 0x11, 1)]
    [InlineData(0xC3, 5, 0x11, 1)]
    [InlineData(0xC3, 3, 0x12, 1)]
    [InlineData(0xC3, 4, 0x22, 1)]
    [InlineData(0xC3, 3, 0x22, 2)]
    public void Another_form_is_refused(byte frame, int components, byte factors, byte predictor)
    {
        var stream = new LosslessJpegStream
        {
            Width = 4,
            Height = 4,
            Frame = frame,
            Components = components,
            FirstFactors = factors,
            Predictor = predictor,
            Tables = [0, 0, 0, 0, 0],
        };

        Assert.Throws<UnsupportedFormatException>(() => Open(stream));
    }

    [Fact]
    public void A_frame_of_more_samples_than_wanted_is_refused_before_its_row_is_rented()
    {
        byte[] data = new LosslessJpegStream { Width = 65535, Height = 65535 }.ToArray();
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Open(data, maxSamples: 1 << 20));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal(LosslessJpegReader.WindowBytes, requested);
    }

    [Fact]
    public void A_row_longer_than_the_memory_left_is_refused_before_it_is_rented()
    {
        const int Width = 1000;
        byte[] data = new LosslessJpegStream { Width = Width, Height = 1 }.ToArray();
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => Open(data, maxRowBytes: 2 * Width - 1));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal(LosslessJpegReader.WindowBytes, requested);
        using LosslessJpegReader reader = Open(data, maxRowBytes: 2 * Width);
        Assert.Equal(Width, reader.Width);
    }

    [Fact]
    public void The_stream_counts_against_the_input_limit()
    {
        byte[] data = new LosslessJpegStream { Width = 1, Height = 1 }
            .Units(1, 1, 1)
            .ToArray();
        var context = new RawDecodeContext(
            DecodeLimits.Default with
            {
                MaxInputBytes = data.Length - 1,
            },
            1,
            CancellationToken.None
        );

        Assert.Throws<ImageLimitExceededException>(() =>
            LosslessJpegReader.Open(ByteSource.FromMemory(data), 0, data.Length, 1, long.MaxValue, false, context)
        );
    }

    private static LosslessJpegReader Open(LosslessJpegStream stream, bool category16HasBits = false) =>
        Open(stream.ToArray(), category16HasBits: category16HasBits);

    private static LosslessJpegReader Open(
        byte[] data,
        long maxSamples = 1 << 20,
        bool category16HasBits = false,
        long maxRowBytes = long.MaxValue
    ) =>
        LosslessJpegReader.Open(
            ByteSource.FromMemory(data),
            0,
            data.Length,
            maxSamples,
            maxRowBytes,
            category16HasBits,
            RawCorpusCase.Context()
        );

    private static int[] ReadRow(LosslessJpegReader reader)
    {
        var row = new ushort[reader.Width * reader.SamplesPerUnit];
        reader.ReadRow(row);
        return [.. row.Select(sample => (int)sample)];
    }
}
