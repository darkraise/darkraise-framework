using System.IO.Compression;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Compression;

public class RawSegmentsTests
{
    // cjxl -d 1 of 16x16 gray samples of 16 bits.
    private const string JpegXlTile =
        "/wpD8JMULQIAE4gCAKwCtZ8gAAAVKqOMG7yc6/nyQ4fFtI3rDG21bWEJY7O9MEhIOEK8jZ7QPNIDnLF8gAeISgtQIQVyANhue7pTjNJFEldoAGD20VCvsyN2BdrC8fmARFQah4kPWY7a3QUfF/8eAJwkhIR/F69Gx5qOoc5jFcDhll9qhceazTiO6Y7YNOp+UgkvRlmrYBgbMESf1G1uAOPaj37zu8wNmr8iN8FRCKTulBBYfB5uUwAd";

    // cjxl -d 0 of 16x16 gray samples, the i-th 37 * i modulo 256.
    private const string JpegXlOf8Bits =
        "/wpDQFC0CAgEAQD4A0sSxYIFUmAD4p3iRUfFGBXvTtTFEJRwkREddNmOAFWDcVXVmuiMpapqTUzxgKpqTThkWm1FMUU2NtPSImSwP/EbUJMg/TuZDKjsPllm4JqAtDZ6RUDIf3qUCiygOqFeG1C8S60NFGS71rq9BrRWtI4B7tzHyuv0G1A8r9oA3CEqPHv8ATxDad2+Y0DByPQ3EIHterJeG9A/L60NkN6KBn1aZkAbMrU2oLqVnJnDCVAFVqsNaKh0/Rwxg9XztY5ZGgCtmzoMMLLqn8zmBgHq31NtQJPl1JO1JAKN/tHfgAoGaT2nJ652e2htgKpltTbwtgAM7sm1AbWe0doAGLAq";

    // The same modulo 65,536, on the PQ curve, whose integers the codec gives as floats.
    private const string JpegXlOnPq =
        "AAAADEpYTCANCocKAAAAFGZ0eXBqeGwgAAAAAGp4bCAAAAAJanhsbAoAAAD0anhsY/8KQwT8AEWPOBwAAAAAAggEAQBcA0sSxYIFUmCN48UYHNeoqIts5OEuxos+xmB4MCMtADzaVFVVVVVVVRWQhZaw2YBHnTCGh5BgWVmlTp5V3wRVVeZylVUCMROO86qqqqqqqkgLtyLhjaqqqqqq6hSOlUJVVVVVVdXLD60wY5Wqqqqqqo68yIopbKuqqqqqqgrRUCvWW6aqqqqqqrCadoSqqqqqqiqQvMJqHYypqqqqqupACawYQaeqqqqqqqr4jrViqh59qqqqqgqrLEeoqqqqqqpq6wes9IGYqqqqqqrmf8AKCtipqqqqqqoK";

    // cjxl -d 0 of 24x24 black pixels of three channels.
    private const string JpegXlOfRgb = "/wpFQEDRIggEAQAcAEsYixWCAwA=";

    public static TheoryData<string> Cases =>
        new(
            RawCorpusCase.All.Where(sample => sample.References.Any(reference => reference.Stage == "samples")).Select(s => s.Id)
        );

    [Fact]
    public void The_corpus_has_every_stored_form() => Assert.Equal(61, Cases.Count);

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_stored_samples_equal_the_reference(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        RawReference reference = sample.References.First(reference => reference.Stage == "samples");
        RawStage expected = reference.Read();

        using RawFrame frame = Decode(sample);

        Assert.Equal((expected.Width, expected.Height, expected.Channels), (frame.Width, frame.Height, frame.Channels));

        // The reference of integers over 16 bits holds the upper 16 of them, and the frame every bit.
        int dropped = expected.IsFloat ? 0 : Math.Max((int)sample.Values(258)[0] - 16, 0);
        Assert.Equal(expected.IsFloat || dropped > 0, frame.IsFloat);
        double step = 1L << dropped;
        double worst = 0;
        for (int i = 0; i < frame.Width * frame.Height * frame.Channels; i++)
        {
            (int y, int x) = Math.DivRem(i, frame.Width * frame.Channels);
            double actual = (frame.IsFloat ? frame.FloatRow(y)[x] : frame.Row(y)[x]) / step;
            double least = expected.IsFloat ? expected.Floats[i] : expected.Integers[i];
            double most = dropped > 0 ? least + 1 : least;
            worst = Math.Max(worst, Math.Max(least - actual, actual - most));
        }

        Assert.InRange(worst, 0, reference.Tolerance);
    }

    [Theory]
    [InlineData("none-interleave-tiles")]
    [InlineData("none-12-strips")]
    [InlineData("ljpeg-tiles-be")]
    [InlineData("jpeg-dct-12")]
    public void The_number_of_workers_changes_nothing(string id)
    {
        using RawFrame one = Decode(RawCorpusCase.Get(id), workers: 1);
        using RawFrame eight = Decode(RawCorpusCase.Get(id), workers: 8);

        Assert.Equal(Integers(one), Integers(eight));
    }

    // Eight tiles, so that eight workers have an eighth of the memory each.
    [Theory]
    [InlineData("jpeg-dct-12")]
    [InlineData("jpeg-xl")]
    public void A_memory_limit_refuses_or_not_whatever_the_number_of_workers(string id)
    {
        (byte[] file, RawSegmentLayout tile, _) = Tile(id);
        RawSegmentLayout layout = tile with { Offsets = Eight(tile.Offsets[0]), ByteCounts = Eight(tile.ByteCounts[0]) };

        string Outcome(long limit, int workers)
        {
            try
            {
                using RawFrame frame = Decode(
                    file,
                    layout,
                    4 * layout.SegmentWidth,
                    2 * layout.SegmentHeight,
                    workers: workers,
                    limits: DecodeLimits.Default with
                    {
                        MaxDecompressedBytes = limit,
                    }
                );
                return string.Join(' ', Integers(frame));
            }
            catch (ImageLimitExceededException e)
            {
                return e.Message;
            }
        }

        int refused = 0;
        const int Limits = 40;
        long limit = 10_000;
        for (int i = 0; i < Limits; i++, limit += limit / 8)
        {
            string one = Outcome(limit, 1);
            Assert.Equal(one, Outcome(limit, 8));
            refused += one.Contains("limit", StringComparison.Ordinal) ? 1 : 0;
        }

        Assert.InRange(refused, 1, Limits - 1);
    }

    // The JPEG decoder holds the whole stream, here with a megabyte behind its end marker.
    [Fact]
    public void A_JPEG_segment_counts_as_a_whole_against_the_memory_limit()
    {
        (byte[] sample, RawSegmentLayout tile, _) = Tile("jpeg-dct-12");
        byte[] file = [.. sample.AsSpan((int)tile.Offsets[0], (int)tile.ByteCounts[0]), .. new byte[1 << 20]];
        RawSegmentLayout layout = tile with { Offsets = Eight(0), ByteCounts = Eight(file.Length) };
        DecodeLimits limits = DecodeLimits.Default with { MaxDecompressedBytes = file.Length };

        foreach (int workers in new[] { 1, 8 })
        {
            Assert.Throws<ImageLimitExceededException>(() => Decode(file, layout, 160, 32, workers: workers, limits: limits));
            DecodeLimits enough = limits with { MaxDecompressedBytes = 2 * file.Length };
            Decode(file, layout, 160, 32, workers: workers, limits: enough).Dispose();
        }
    }

    // A tile's sides are multiples of 16, so it may be larger than a picture that is as large as the limits allow.
    [Theory]
    [InlineData("none")]
    [InlineData("jpeg-dct-12")]
    [InlineData("jpeg-xl")]
    public void A_tile_may_reach_past_the_limits_of_the_picture(string id)
    {
        (byte[] file, RawSegmentLayout tile, int[] first) = Tile(id);
        DecodeLimits limits = DecodeLimits.Default with { MaxWidth = 5, MaxHeight = 3, MaxPixels = 15 };

        using RawFrame frame = Decode(file, tile, 5, 3, limits: limits);

        Assert.Equal(first, frame.Row(0).ToArray().Select(sample => (int)sample));
    }

    // The codecs count pixels against their limits, and three channels hold three times the samples.
    [Theory]
    [InlineData(34892, 1)]
    [InlineData(34892, 3)]
    [InlineData(52546, 1)]
    [InlineData(52546, 3)]
    public void A_stream_of_more_than_twice_its_tiles_samples_is_refused(int compression, int channels)
    {
        byte[] stream = Convert.FromBase64String(JpegXlOfRgb);
        int side = 24;
        if (compression == 34892)
        {
            RawCorpusCase sample = RawCorpusCase.Get("lossy-jpeg-rgb-444");
            RawSegmentLayout stored = LayoutOf(sample);
            Assert.Equal(stored.SegmentWidth, stored.SegmentHeight);
            stream = File.ReadAllBytes(sample.FilePath).AsSpan((int)stored.Offsets[0], (int)stored.ByteCounts[0]).ToArray();
            side = stored.SegmentWidth;
        }

        // A quarter of the stream's pixels for three channels, all of them for one.
        int width = channels == 3 ? side / 4 : side;
        RawSegmentLayout tile = Uncompressed(width, side, 8, stream.Length) with { Compression = compression };

        Assert.Throws<ImageLimitExceededException>(() => Decode(stream, tile, width, side, channels));
    }

    // A row of one sample more than the whole tile of 16x16 has, which the buffers of its decoder do not hold.
    [Fact]
    public void A_lossless_JPEG_frame_of_longer_rows_than_its_tile_has_samples_is_refused()
    {
        byte[] stream = new LosslessJpegStream { Width = 257, Height = 1 }.ToArray();
        RawSegmentLayout tile = Uncompressed(16, 16, 8, stream.Length) with { Compression = 7 };

        var failure = Assert.Throws<MalformedFileException>(() => Decode(stream, tile, 16, 16));

        Assert.Contains("rows of 257 samples", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_JPEG_segment_of_four_inks_is_refused()
    {
        byte[] stream = File.ReadAllBytes(
            global::Darkraise.Imaging.Testing.VerificationAssets.Path(
                "conformance/jpeg/cases/synthetic-huff-base-cmyk-app14-q90.jpg"
            )
        );
        ImageInfo info = CodecRegistry.CreateDefault().Identify(ByteSource.FromMemory(stream));
        RawSegmentLayout strip = Uncompressed(info.Width, info.Height, 8, stream.Length) with { Compression = 34892 };

        Assert.Throws<UnsupportedFormatException>(() => Decode(stream, strip, info.Width, info.Height, channels: 3));
    }

    // dng_validate gives these numbers for a file of 10, 12 or 14 bits with the same stream of 16.
    [Fact]
    public void A_JPEG_XL_stream_of_more_bits_than_its_file_holds_the_files_numbers()
    {
        RawCorpusCase sample = RawCorpusCase.Get("jxl-mosaic");
        RawSegmentLayout layout = LayoutOf(sample) with { BitsPerSample = 12 };

        using RawFrame frame = Decode(File.ReadAllBytes(sample.FilePath), layout, 96, 80);

        Assert.Equal(sample.Read("samples").Integers, Integers(frame));
    }

    // dng_validate's numbers.
    [Theory]
    [InlineData("jpeg-xl-8", 8, 0xFF)]
    [InlineData("jpeg-xl-pq", 16, 0xFFFF)]
    [InlineData("jpeg-xl-pq", 12, 0xFFFF)]
    public void A_JPEG_XL_stream_may_be_of_8_bits_or_on_a_curve(string id, int bits, int mask)
    {
        (byte[] file, RawSegmentLayout tile, _) = Tile(id);

        using RawFrame frame = Decode(file, tile with { BitsPerSample = bits }, 16, 16);

        Assert.Equal(Enumerable.Range(0, 256).Select(i => (ushort)(i * 37 & mask)), Integers(frame));
    }

    // dng_validate takes 16 bits only, but the stream says all there is to know.
    [Theory]
    [InlineData(24)]
    [InlineData(32)]
    public void A_JPEG_XL_stream_of_floats_may_stand_in_a_file_of_deeper_ones(int bits)
    {
        RawCorpusCase sample = RawCorpusCase.Get("jxl-linear-float");
        RawSegmentLayout layout = LayoutOf(sample) with { BitsPerSample = bits };
        using RawFrame expected = Decode(sample);

        using RawFrame frame = Decode(File.ReadAllBytes(sample.FilePath), layout, 96, 80, channels: 3, isFloat: true);

        Assert.Equal(expected.FloatRow(79).ToArray(), frame.FloatRow(79).ToArray());
    }

    // As dng_validate refuses them.
    [Theory]
    [InlineData("jxl-linear-float", 8, false)]
    [InlineData("jxl-linear-float", 12, false)]
    [InlineData("jxl-linear-float", 16, false)]
    [InlineData("jxl-linear-rgb16", 8, false)]
    [InlineData("jxl-linear-rgb16", 16, true)]
    [InlineData("jpeg-xl-8", 12, false)]
    [InlineData("jpeg-xl-8", 16, false)]
    [InlineData("jpeg-xl-8", 16, true)]
    [InlineData("jpeg-xl-pq", 16, true)]
    public void A_JPEG_XL_stream_of_another_sample_type_than_its_file_is_refused(string id, int bits, bool isFloat)
    {
        (byte[] file, RawSegmentLayout tile, _) = Tile(id);
        RawSegmentLayout layout = tile with { BitsPerSample = bits };
        int channels = id.StartsWith("jxl-linear", StringComparison.Ordinal) ? 3 : 1;

        var failure = Assert.Throws<MalformedFileException>(() =>
            Decode(file, layout, layout.SegmentWidth, layout.SegmentHeight, channels, isFloat)
        );

        Assert.Contains("JPEG XL", failure.Message, StringComparison.Ordinal);
    }

    // dng_validate reads the same samples from a file whose tables stand in tag 347.
    [Theory]
    [InlineData("lossy-jpeg-gray", 34892)]
    [InlineData("lossy-jpeg-rgb-444", 34892)]
    [InlineData("jpeg-dct-12", 7)]
    public void JPEG_segments_may_leave_their_tables_to_the_file(string id, int compression)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        RawSegmentLayout layout = LayoutOf(sample);
        byte[] file = File.ReadAllBytes(sample.FilePath);
        List<byte> tables = [0xFF, 0xD8, 0xFF, 0xDD, 0, 4, 0, 1];
        List<byte> rest = [];
        var offsets = new long[layout.Offsets.Length];
        for (int i = 0; i < offsets.Length; i++)
        {
            offsets[i] = rest.Count;
            rest.AddRange([0xFF, 0xD8]);
            ReadOnlySpan<byte> stream = file.AsSpan((int)layout.Offsets[i], (int)layout.ByteCounts[i]);
            int at = 2;
            while (stream[at + 1] != 0xDA)
            {
                int length = 2 + (stream[at + 2] << 8 | stream[at + 3]);
                bool isTable = stream[at + 1] is 0xDB or 0xC4;
                if (!isTable || i == 0)
                    (isTable ? tables : rest).AddRange(stream.Slice(at, length));
                at += length;
            }

            rest.AddRange(stream[at..]);
        }

        RawSegmentLayout shared = layout with
        {
            Offsets = offsets,
            ByteCounts = [.. offsets.Select((offset, i) => (i + 1 < offsets.Length ? offsets[i + 1] : rest.Count) - offset)],
            JpegTables = [.. tables, 0xFF, 0xD9],
        };
        (int width, int height, int channels) = (
            (int)sample.Values(256)[0],
            (int)sample.Values(257)[0],
            (int)First(sample, 277, 1)
        );
        using RawFrame whole = Decode(sample);
        using RawFrame frame = Decode([.. rest], shared, width, height, channels);

        Assert.Equal(compression, layout.Compression);
        Assert.Equal(Integers(whole), Integers(frame));
        Assert.Throws<MalformedFileException>(() =>
            Decode([.. rest], shared with { JpegTables = null }, width, height, channels)
        );
        Assert.Throws<MalformedFileException>(() =>
            Decode([.. rest], shared with { JpegTables = [.. tables.Take(20)] }, width, height, channels)
        );
        Assert.Throws<MalformedFileException>(() =>
            Decode([.. rest], shared with { JpegTables = [.. tables.Skip(2)] }, width, height, channels)
        );
    }

    // As dng_validate has it.
    [Fact]
    public void Damaged_shared_JPEG_tables_matter_to_DCT_segments_only()
    {
        RawCorpusCase lossless = RawCorpusCase.Get("ljpeg-1c");
        RawCorpusCase dct = RawCorpusCase.Get("lossy-jpeg-rgb-444");

        using RawFrame ignored = With(lossless, new byte[40]);
        using RawFrame none = With(dct, []);
        using RawFrame whole = Decode(dct);

        Assert.Equal(lossless.Read("samples").Integers, Integers(ignored));
        Assert.Equal(Integers(whole), Integers(none));
        Assert.Throws<MalformedFileException>(() => With(dct, new byte[40]));

        static RawFrame With(RawCorpusCase sample, byte[] tables) =>
            Decode(
                File.ReadAllBytes(sample.FilePath),
                LayoutOf(sample) with
                {
                    JpegTables = tables,
                },
                (int)sample.Values(256)[0],
                (int)sample.Values(257)[0],
                (int)First(sample, 277, 1)
            );
    }

    // The decoder holds the tables once for all segments, and its codec a copy in front of the segment it decodes.
    [Fact]
    public void Shared_JPEG_tables_count_against_the_memory_limit()
    {
        (byte[] file, RawSegmentLayout tile, _) = Tile("jpeg-dct-12");
        byte[] tables = QuantizationTables(1 << 20);
        RawSegmentLayout layout = tile with
        {
            Offsets = Eight(tile.Offsets[0]),
            ByteCounts = Eight(tile.ByteCounts[0]),
            JpegTables = tables,
        };
        DecodeLimits once = DecodeLimits.Default with { MaxDecompressedBytes = tables.Length * 3 / 2 };
        DecodeLimits twice = once with { MaxDecompressedBytes = tables.Length * 5 / 2 };

        foreach (int workers in new[] { 1, 8 })
        {
            Assert.Throws<ImageLimitExceededException>(() => Decode(file, layout, 160, 32, workers: workers, limits: once));
            Decode(file, layout, 160, 32, workers: workers, limits: twice).Dispose();
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void Shared_JPEG_tables_over_the_memory_limit_take_none_of_it(int workers)
    {
        const int Limit = 4_000_000;
        (byte[] file, RawSegmentLayout tile, _) = Tile("jpeg-dct-12");
        RawSegmentLayout layout = tile with
        {
            Offsets = Eight(tile.Offsets[0]),
            ByteCounts = Eight(tile.ByteCounts[0]),
            JpegTables = QuantizationTables(24_000_000),
        };
        DecodeLimits limits = DecodeLimits.Default with { MaxDecompressedBytes = Limit };
        long before = GC.GetAllocatedBytesForCurrentThread();

        long requested = Requested(() =>
            Assert.Throws<ImageLimitExceededException>(() => Decode(file, layout, 160, 32, workers: workers, limits: limits))
        );

        Assert.InRange(requested, 1, Limit);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 1, Limit);
    }

    [Fact]
    public void Shared_JPEG_tables_count_with_every_segment_against_the_input_limit()
    {
        (byte[] file, RawSegmentLayout tile, _) = Tile("jpeg-dct-12");
        byte[] tables = QuantizationTables(1000);
        RawSegmentLayout layout = tile with
        {
            Offsets = Eight(tile.Offsets[0]),
            ByteCounts = Eight(tile.ByteCounts[0]),
            JpegTables = tables,
        };
        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = 8 * (tile.ByteCounts[0] + tables.Length) };

        Decode(file, layout, 160, 32, limits: limits).Dispose();
        Assert.Throws<ImageLimitExceededException>(() =>
            Decode(file, layout, 160, 32, limits: limits with { MaxInputBytes = limits.MaxInputBytes - 1 })
        );
    }

    // The largest number of each depth is rounded to the 24 bits of a float.
    [Theory]
    [InlineData(17, false, "00 00 80 01 FF FF E0", 1f, 7f, 131071f)]
    [InlineData(20, false, "00 00 1F FF FF 80 00 00", 1f, 1048575f, 524288f)]
    [InlineData(24, false, "00 00 01 00 FF FF FF FF FF", 1f, 65535f, 16777215f)]
    [InlineData(24, true, "00 00 01 00 FF FF FF FF FF", 1f, 65535f, 16777215f)]
    [InlineData(32, false, "00 00 00 01 00 00 FF FF FF FF FF FF", 1f, 65535f, 4294967296f)]
    [InlineData(32, true, "01 00 00 00 FF FF 00 00 FF FF FF FF", 1f, 65535f, 4294967296f)]
    public void Integers_over_16_bits_keep_every_bit_as_floats(
        int bits,
        bool littleEndian,
        string stored,
        params float[] expected
    )
    {
        byte[] file = Convert.FromHexString(stored.Replace(" ", "", StringComparison.Ordinal));
        RawSegmentLayout layout = Uncompressed(3, 1, bits, file.Length) with
        {
            LittleEndian = littleEndian,
            IntegersAsFloats = true,
        };

        using RawFrame frame = Decode(file, layout, 3, 1, isFloat: true);

        Assert.Equal(expected, frame.FloatRow(0).ToArray());
    }

    // Any other frame or depth would drop bits, or take the bytes in the wrong order.
    [Theory]
    [InlineData(1, 24, false)]
    [InlineData(8, 32, false)]
    [InlineData(1, 16, true)]
    [InlineData(7, 16, true)]
    [InlineData(8, 12, true)]
    public void Integers_are_read_as_floats_only_over_16_bits_and_into_floats(int compression, int bits, bool isFloat)
    {
        RawSegmentLayout layout = Uncompressed(4, 4, bits, 64) with { Compression = compression, IntegersAsFloats = true };

        Assert.Throws<UnsupportedFormatException>(() => Decode(new byte[64], layout, 4, 4, isFloat: isFloat));
    }

    // dng_validate gives these for a tile whose samples are their own places in the stream.
    [Fact]
    public void A_tile_of_blocks_holds_block_after_block()
    {
        byte[] tile = MemoryMarshal.AsBytes<ushort>([.. Enumerable.Range(0, 128).Select(i => (ushort)i)]).ToArray();
        RawSegmentLayout layout = Uncompressed(16, 8, 16, tile.Length) with { BlockRows = 2, BlockColumns = 4 };

        using RawFrame frame = Decode(tile, layout, 16, 7);

        Assert.Equal([0, 1, 2, 3, 8, 9, 10, 11, 16, 17, 18, 19, 24, 25, 26, 27], frame.Row(0).ToArray());
        Assert.Equal([4, 5, 6, 7, 12, 13, 14, 15, 20, 21, 22, 23, 28, 29, 30, 31], frame.Row(1).ToArray());
        Assert.Equal([96, 97, 98, 99, 104, 105, 106, 107, 112, 113, 114, 115, 120, 121, 122, 123], frame.Row(6).ToArray());
    }

    // Five columns in three fields of 2, 2 and 1, three rows in two of 2 and 1; pixels of three samples stay together.
    [Fact]
    public void Interleaved_pixels_of_three_channels_go_to_their_columns()
    {
        byte[] stored = [.. Enumerable.Range(0, 45).Select(i => (byte)i)];
        RawSegmentLayout layout = Uncompressed(5, 3, 8, stored.Length) with { RowInterleave = 2, ColumnInterleave = 3 };

        using RawFrame frame = Decode(stored, layout, 5, 3, channels: 3);

        Assert.Equal([0, 1, 2, 6, 7, 8, 12, 13, 14, 3, 4, 5, 9, 10, 11], frame.Row(0).ToArray());
        Assert.Equal([30, 31, 32, 36, 37, 38, 42, 43, 44, 33, 34, 35, 39, 40, 41], frame.Row(1).ToArray());
        Assert.Equal([15, 16, 17, 21, 22, 23, 27, 28, 29, 18, 19, 20, 24, 25, 26], frame.Row(2).ToArray());
    }

    // The numbers dng_validate gives for these words.
    [Fact]
    public void Short_floats_keep_their_small_numbers_and_have_no_infinity()
    {
        byte[] words24 = [1, 0, 0, 0, 0, 1, 1, 0, 0x80, 0xFF, 0xFF, 0x7E, 0, 0, 0x7F, 0, 0, 0xFF, 0, 0x80, 0x7F, 0, 0x80, 0x3E];
        byte[] words16 = [1, 0, 0, 4, 1, 0x80, 0xFF, 0x7B, 0, 0x7C, 0, 0xFC, 0, 0x7E, 0x55, 0x35];

        using RawFrame f24 = Decode(words24, Uncompressed(8, 1, 24, 24), 8, 1, isFloat: true);
        using RawFrame f16 = Decode(words16, Uncompressed(8, 1, 16, 16), 8, 1, isFloat: true);

        Assert.Equal(
            [3.308722450212111e-24f, 2.168404344971009e-19f, -3.308722450212111e-24f, 1.8446603336221196e+19f],
            f24.FloatRow(0)[..4].ToArray()
        );
        Assert.Equal([1.8446603336221196e+19f, -1.8446603336221196e+19f, 0, 0.75f], f24.FloatRow(0)[4..].ToArray());
        Assert.Equal(
            [5.960464477539063e-08f, 6.103515625e-05f, -5.960464477539063e-08f, 65504, 65504, -65504, 0, 0.333251953125f],
            f16.FloatRow(0).ToArray()
        );
    }

    [Fact]
    public void A_bottom_tile_may_leave_out_the_rows_below_the_picture()
    {
        byte[] tiles = [.. Enumerable.Range(0, 24).Select(i => (byte)i)];
        RawSegmentLayout layout = Uncompressed(4, 4, 8, 0) with { Offsets = [0, 16], ByteCounts = [16, 8] };

        using RawFrame frame = Decode(tiles, layout, 4, 6);

        Assert.Equal([20, 21, 22, 23], frame.Row(5).ToArray());
    }

    // A cut after the last sample leaves the picture whole: in the JPEG end marker, or in the end of the Deflate block and
    // its checksum. Every other one is found.
    [Theory]
    [InlineData("ljpeg-2c-p1")]
    [InlineData("ljpeg-restart-p6")]
    [InlineData("deflate-16-p2")]
    [InlineData("lossy-jpeg-gray")]
    public void A_segment_cut_anywhere_fails_or_is_whole(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        byte[] file = File.ReadAllBytes(sample.FilePath);
        RawSegmentLayout layout = LayoutOf(sample);
        using RawFrame whole = Decode(sample);
        int refused = 0;
        for (int length = 0; length < layout.ByteCounts[0]; length++)
        {
            try
            {
                using RawFrame frame = Decode(file, layout with { ByteCounts = [length] }, whole.Width, whole.Height);
                Assert.Equal(Integers(whole), Integers(frame));
            }
            catch (MalformedFileException)
            {
                refused++;
            }
        }

        Assert.InRange(refused, layout.ByteCounts[0] - 5, layout.ByteCounts[0]);
    }

    [Fact]
    public void Of_several_damaged_segments_the_first_is_reported()
    {
        RawCorpusCase sample = RawCorpusCase.Get("none-12-strips");
        RawSegmentLayout layout = LayoutOf(sample);
        long[] counts = [.. layout.ByteCounts.Select((count, i) => i == 0 ? count : count - i)];
        byte[] file = File.ReadAllBytes(sample.FilePath);

        foreach (int workers in new[] { 1, 8 })
        {
            var failure = Assert.Throws<MalformedFileException>(() =>
                Decode(file, layout with { ByteCounts = counts }, 96, 80, workers: workers)
            );
            Assert.StartsWith("Segment 1 ", failure.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void An_unknown_compression_is_refused_by_its_number()
    {
        RawCorpusCase sample = RawCorpusCase.Get("refuse-compression");

        var failure = Assert.Throws<UnsupportedFormatException>(() => Decode(sample));

        Assert.Contains("compression 5 ", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(7, 1, 32, false)]
    [InlineData(7, 1, 16, true)]
    [InlineData(34892, 1, 16, true)]
    [InlineData(8, 2, 12, false)]
    [InlineData(8, 3, 16, false)]
    [InlineData(8, 34893, 24, true)]
    [InlineData(52546, 1, 24, false)]
    [InlineData(1, 1, 24, false)]
    [InlineData(1, 1, 32, false)]
    [InlineData(8, 1, 20, false)]
    [InlineData(8, 2, 32, false)]
    public void A_combination_no_writer_makes_is_refused(int compression, int predictor, int bits, bool isFloat)
    {
        RawSegmentLayout layout = Uncompressed(4, 4, bits, 64) with { Compression = compression, Predictor = predictor };

        Assert.Throws<UnsupportedFormatException>(() => Decode(new byte[64], layout, 4, 4, isFloat: isFloat));
    }

    [Theory]
    [InlineData(-1, 16)]
    [InlineData(0, 0)]
    [InlineData(49, 16)]
    [InlineData(long.MaxValue, 16)]
    [InlineData(0, long.MaxValue)]
    public void A_segment_outside_the_file_is_refused(long offset, long count)
    {
        RawSegmentLayout layout = Uncompressed(4, 4, 8, 0) with { Offsets = [offset], ByteCounts = [count] };

        Assert.Throws<MalformedFileException>(() => Decode(new byte[64], layout, 4, 4));
    }

    [Fact]
    public void A_layout_that_does_not_cover_the_picture_is_refused()
    {
        RawSegmentLayout layout = Uncompressed(4, 4, 8, 16);

        Assert.Throws<MalformedFileException>(() => Decode(new byte[64], layout, 5, 4));
        Assert.Throws<MalformedFileException>(() => Decode(new byte[64], layout with { BlockRows = 3 }, 4, 4));
    }

    // GoPro's VC-5 is a compression of mosaics.
    [Fact]
    public void Compression_9_of_a_picture_without_a_mosaic_is_refused() =>
        Assert.Throws<UnsupportedFormatException>(() =>
            Decode(new byte[64], Uncompressed(4, 4, 16, 64) with { Compression = 9 }, 4, 4)
        );

    // A frame of this size would take 512 MB.
    [Fact]
    public void The_checks_before_a_frame_is_rented_refuse_what_the_decode_would()
    {
        const int Side = 16000;
        RawSegmentLayout good = Uncompressed(Side, Side, 16, 64);

        long requested = Requested(() =>
        {
            Check(good);
            Check(good with { Compression = 9 });
            Assert.Throws<UnsupportedFormatException>(() => Check(good with { Compression = 5 }));
            Assert.Throws<UnsupportedFormatException>(() => Check(good with { Compression = 9 }, isFloat: true));
            Assert.Throws<UnsupportedFormatException>(() => Check(good with { Compression = 9, SegmentHeight = Side / 2 }));
            Assert.Throws<UnsupportedFormatException>(() => Check(good with { Compression = 9, RowInterleave = 2 }));
            Assert.Throws<UnsupportedFormatException>(() => Check(good with { Compression = 8, Predictor = 3 }));
            Assert.Throws<UnsupportedFormatException>(() => Check(good with { Compression = 34892 }, isFloat: true));
            Assert.Throws<MalformedFileException>(() => Check(good with { BlockColumns = 3 }));
            Assert.Throws<MalformedFileException>(() => Check(good with { SegmentHeight = Side / 2 }));
            Assert.Throws<MalformedFileException>(() => Check(good with { Offsets = [1] }));
            Assert.Throws<ImageLimitExceededException>(() => Check(good, inputBytes: 63));
        });

        Assert.Equal(0, requested);

        static void Check(RawSegmentLayout layout, bool isFloat = false, long inputBytes = 64) =>
            RawSegments.Check(
                ByteSource.FromMemory(new byte[64]),
                layout,
                Side,
                Side,
                isFloat,
                DecodeLimits.Default with
                {
                    MaxInputBytes = inputBytes,
                }
            );
    }

    [Fact]
    public void Overlapping_segments_count_each_time_against_the_input_limit()
    {
        RawSegmentLayout layout = Uncompressed(4, 1, 8, 0) with { Offsets = [0, 0, 0], ByteCounts = [4, 4, 4] };
        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = 12 };

        using RawFrame frame = Decode([1, 2, 3, 4], layout, 4, 3, limits: limits);

        Assert.Equal([1, 2, 3, 4], frame.Row(2).ToArray());
        Assert.Throws<ImageLimitExceededException>(() =>
            Decode([1, 2, 3, 4], layout, 4, 3, limits: limits with { MaxInputBytes = 11 })
        );
    }

    // A codec reads the headers of a segment as often as the file names it.
    [Fact]
    public void Segments_that_share_more_than_16_MB_are_refused()
    {
        byte[] file = new byte[1 << 20];

        Decode(file, Same(17), 4, 17).Dispose();
        Assert.Throws<ImageLimitExceededException>(() => Decode(file, Same(18), 4, 18));

        RawSegmentLayout Same(int segments) =>
            Uncompressed(4, 1, 8, 0) with
            {
                Offsets = new long[segments],
                ByteCounts = [.. Enumerable.Repeat(file.LongLength, segments)],
            };
    }

    // A tile whose frame declares 65535x65535 samples, and one whose Deflate data goes on for 64 MB.
    [Fact]
    public void A_segment_far_larger_than_its_place_takes_no_memory()
    {
        byte[] frameHeader = new LosslessJpegStream { Width = 65535, Height = 65535 }.ToArray();
        using var deflated = new MemoryStream();
        using (var zlib = new ZLibStream(deflated, CompressionMode.Compress, leaveOpen: true))
        {
            for (int i = 0; i < 64; i++)
                zlib.Write(new byte[1 << 20]);
        }

        RawSegmentLayout jpeg = Uncompressed(16, 16, 16, frameHeader.Length) with { Compression = 7 };
        RawSegmentLayout deflate = Uncompressed(16, 16, 16, (int)deflated.Length) with { Compression = 8 };

        long jpegBytes = Requested(() => Assert.Throws<ImageLimitExceededException>(() => Decode(frameHeader, jpeg, 16, 16)));
        long deflateBytes = Requested(() => Decode(deflated.ToArray(), deflate, 16, 16).Dispose());

        Assert.InRange(jpegBytes, 1, 70_000);
        Assert.InRange(deflateBytes, 1, 70_000);
    }

    [Fact]
    public void Fewer_workers_run_when_the_memory_limit_asks_for_it()
    {
        RawCorpusCase sample = RawCorpusCase.Get("ljpeg-tiles-be");
        RawSegmentLayout layout = LayoutOf(sample);
        byte[] file = File.ReadAllBytes(sample.FilePath);
        using RawFrame expected = Decode(sample);
        long held = RawSegmentDecoder.HeldBytes(layout, expected);
        long picture = 90 * 70 * 2;
        DecodeLimits limits = DecodeLimits.Default with { MaxDecompressedBytes = picture + 3 * held - 1 };

        long requested = Requested(() =>
        {
            using RawFrame frame = Decode(file, layout, 90, 70, workers: 8, limits: limits);
            Assert.Equal(Integers(expected), Integers(frame));
        });

        Assert.Equal(picture + 2 * held, requested);
        Assert.Throws<ImageLimitExceededException>(() =>
            Decode(file, layout, 90, 70, limits: limits with { MaxDecompressedBytes = picture + held - 1 })
        );
    }

    [Theory]
    [InlineData("none-16-le")]
    [InlineData("ljpeg-1c")]
    [InlineData("deflate-16-p2")]
    [InlineData("jxl-mosaic")]
    public void A_cancelled_decode_stops(string id)
    {
        using var cancel = new CancellationTokenSource();
        RawCorpusCase sample = RawCorpusCase.Get(id);
        var source = new CancellingSource(File.ReadAllBytes(sample.FilePath), cancel);
        RawSegmentLayout layout = LayoutOf(sample);
        using RawFrame frame = Frame(96, 80, 1, false, DecodeLimits.Default);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            RawSegments.Decode(source, layout, frame, new RawDecodeContext(DecodeLimits.Default, 1, cancel.Token))
        );
    }

    // Empty stored blocks: Deflate data of any length that holds no byte.
    [Fact]
    public void A_cancelled_decode_stops_inside_Deflate_data_without_output()
    {
        using var cancel = new CancellationTokenSource();
        var source = new EmptyBlocks(cancel);
        RawSegmentLayout layout = Uncompressed(16, 16, 16, (int)source.Length) with { Compression = 8 };
        using RawFrame frame = Frame(16, 16, 1, false, DecodeLimits.Default);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            RawSegments.Decode(source, layout, frame, new RawDecodeContext(DecodeLimits.Default, 1, cancel.Token))
        );
        Assert.Equal(0, source.ReadsAfterCancel);
    }

    // A file, one tile of it and the first five samples of that tile.
    private static (byte[] File, RawSegmentLayout Tile, int[] First) Tile(string id)
    {
        if (id == "none")
        {
            byte[] stored = [.. Enumerable.Range(0, 256).Select(i => (byte)i)];
            return (stored, Uncompressed(16, 16, 8, stored.Length), [0, 1, 2, 3, 4]);
        }

        // dng_validate's samples.
        (string Stream, int Bits, int[] First)? made = id switch
        {
            "jpeg-xl" => (JpegXlTile, 16, [8777, 10674, 1417, 2409, 3277]),
            "jpeg-xl-8" => (JpegXlOf8Bits, 8, [0, 37, 74, 111, 148]),
            "jpeg-xl-pq" => (JpegXlOnPq, 16, [0, 37, 74, 111, 148]),
            _ => null,
        };
        if (made is var (base64, bits, first))
        {
            byte[] stream = Convert.FromBase64String(base64);
            return (stream, Uncompressed(16, 16, bits, stream.Length) with { Compression = 52546 }, first);
        }

        RawCorpusCase sample = RawCorpusCase.Get(id);
        RawSegmentLayout layout = LayoutOf(sample);
        return (
            File.ReadAllBytes(sample.FilePath),
            layout with
            {
                Offsets = [layout.Offsets[0]],
                ByteCounts = [layout.ByteCounts[0]],
            },
            [.. sample.Read("samples").Integers[..5].ToArray().Select(value => (int)value)]
        );
    }

    private static long[] Eight(long value) => [.. Enumerable.Repeat(value, 8)];

    // A tables-only stream that states one quantization table again and again, in at least this many bytes.
    private static byte[] QuantizationTables(int length)
    {
        byte[] table = [0xFF, 0xDB, 0, 67, 0, .. Enumerable.Repeat((byte)1, 64)];
        return [0xFF, 0xD8, .. Enumerable.Repeat(table, length / table.Length + 1).SelectMany(bytes => bytes), 0xFF, 0xD9];
    }

    // Cancels after a megabyte.
    private sealed class EmptyBlocks(CancellationTokenSource cancel) : IByteSource
    {
        public int ReadsAfterCancel { get; private set; }

        public long Length => 50_000_002;

        public int ReadAt(long offset, Span<byte> destination)
        {
            ReadsAfterCancel += cancel.IsCancellationRequested ? 1 : 0;
            int count = (int)Math.Min(destination.Length, Length - offset);
            for (int i = 0; i < count; i++)
                destination[i] =
                    offset + i < 2 ? (byte)(offset + i == 0 ? 0x78 : 0x01) : (byte)((offset + i - 2) % 5 < 3 ? 0 : 0xFF);
            if (offset > 1_000_000)
                cancel.Cancel();
            return count;
        }

        public void Dispose() { }
    }

    // Cancels during the first read.
    private sealed class CancellingSource(byte[] data, CancellationTokenSource cancel) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(data);

        public long Length => _inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            cancel.Cancel();
            return _inner.ReadAt(offset, destination);
        }

        public void Dispose() => _inner.Dispose();
    }

    private static long Requested(Action action)
    {
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            action();
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requested;
    }

    // One little-endian segment at the start of the file.
    private static RawSegmentLayout Uncompressed(int width, int height, int bits, int length) =>
        new()
        {
            Compression = 1,
            BitsPerSample = bits,
            IntegersAsFloats = false,
            LittleEndian = true,
            SegmentWidth = width,
            SegmentHeight = height,
            Offsets = [0],
            ByteCounts = [length],
        };

    private static ushort[] Integers(RawFrame frame) =>
        [.. Enumerable.Range(0, frame.Height).SelectMany(y => frame.Row(y).ToArray())];

    private static RawFrame Decode(RawCorpusCase sample, int workers = 1) =>
        Decode(
            File.ReadAllBytes(sample.FilePath),
            LayoutOf(sample),
            (int)sample.Values(256)[0],
            (int)sample.Values(257)[0],
            (int)First(sample, 277, 1),
            First(sample, 339, 1) == 3 || sample.Values(258)[0] > 16,
            workers
        );

    private static RawFrame Decode(
        byte[] file,
        RawSegmentLayout layout,
        int width,
        int height,
        int channels = 1,
        bool isFloat = false,
        int workers = 1,
        DecodeLimits? limits = null
    )
    {
        var context = new RawDecodeContext(limits ?? DecodeLimits.Default, workers, CancellationToken.None);
        RawFrame frame = Frame(width, height, channels, isFloat, context.Limits);
        try
        {
            RawSegments.Decode(ByteSource.FromMemory(file), layout, frame, context);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    private static RawSegmentLayout LayoutOf(RawCorpusCase sample)
    {
        bool tiled = sample.Values(322).Length > 0;
        ulong[] block = sample.Values(50974);
        return new RawSegmentLayout
        {
            Compression = (int)sample.Values(259)[0],
            Predictor = (int)First(sample, 317, 1),
            BitsPerSample = (int)sample.Values(258)[0],
            IntegersAsFloats = First(sample, 339, 1) != 3 && sample.Values(258)[0] > 16,
            LittleEndian = File.ReadAllBytes(sample.FilePath)[0] == 'I',
            SegmentWidth = (int)sample.Values((ushort)(tiled ? 322 : 256))[0],
            SegmentHeight = (int)sample.Values((ushort)(tiled ? 323 : 278))[0],
            Offsets = [.. sample.Values((ushort)(tiled ? 324 : 273)).Select(value => (long)value)],
            ByteCounts = [.. sample.Values((ushort)(tiled ? 325 : 279)).Select(value => (long)value)],
            RowInterleave = (int)First(sample, 50975, 1),
            ColumnInterleave = (int)First(sample, 52547, 1),
            BlockRows = block is [var rows, _] ? (int)rows : 1,
            BlockColumns = block is [_, var columns] ? (int)columns : 1,
        };
    }

    private static ulong First(RawCorpusCase sample, ushort tag, ulong fallback) =>
        sample.Values(tag) is [var value, ..] ? value : fallback;

    internal static RawFrame Frame(int width, int height, int channels, bool isFloat, DecodeLimits limits) =>
        RawFrame.Create(
            width,
            height,
            channels,
            isFloat,
            new RawFrameFacts
            {
                ActiveArea = new RectI(0, 0, width, height),
                Crop = new RectI(0, 0, width, height),
                Levels = null!,
                Color = default,
            },
            limits
        );
}
