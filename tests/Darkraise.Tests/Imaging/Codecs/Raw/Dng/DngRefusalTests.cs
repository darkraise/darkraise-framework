using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw.Compression;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Dng;

public class DngRefusalTests
{
    [Theory]
    [InlineData("refuse-cut", typeof(MalformedFileException))]
    [InlineData("refuse-white-below-black", typeof(MalformedFileException))]
    [InlineData("refuse-huge", typeof(ImageLimitExceededException))]
    [InlineData("refuse-staggered-layout", typeof(UnsupportedFormatException))]
    [InlineData("refuse-cfa-four-colours", typeof(UnsupportedFormatException))]
    [InlineData("refuse-linear-four", typeof(UnsupportedFormatException))]
    [InlineData("refuse-planar", typeof(UnsupportedFormatException))]
    public void A_refused_structure_has_no_size(string id, Type expected) =>
        Assert.Throws(expected, () => DngTestFile.Size(File.ReadAllBytes(RawCorpusCase.Get(id).FilePath)));

    // The strip ends past the file, or inside it with too few bytes for the rows.
    [Theory]
    [InlineData(4000 * 4000 * 2)]
    [InlineData(64)]
    public void A_file_whose_samples_are_cut_is_refused_before_a_frame_is_rented(int stripBytes)
    {
        byte[] file = DngTestFile.Build(raw =>
            raw.Set(256, 4, 4000).Set(257, 4, 4000).Set(278, 4, 4000).Set(279, 4, (ulong)stripBytes)
        );

        long requested = DngTestFile.Requested(() => Assert.Throws<MalformedFileException>(() => Frame(file)));

        Assert.InRange(requested, 0, 4096);
    }

    public static TheoryData<string> Unread => [.. s_unread.Keys];

    private static readonly Dictionary<string, (Type Failure, Action<TiffTestDirectory> Change)> s_unread = new()
    {
        ["LZW"] = (typeof(UnsupportedFormatException), raw => raw.Set(259, 3, 5)),
        ["another maker's compression"] = (typeof(UnsupportedFormatException), raw => raw.Set(259, 3, 34713)),
        ["lossy JPEG of 32 bits"] = (typeof(UnsupportedFormatException), raw => raw.Set(259, 3, 34892).Set(258, 3, 32)),
        ["differences of floats on integers"] = (typeof(UnsupportedFormatException), raw => raw.Set(259, 3, 8).Set(317, 3, 3)),
        ["part of a block"] = (typeof(MalformedFileException), raw => raw.Set(259, 3, 52546).Set(50974, 3, 3, 3)),
        ["more bytes than a decode may read"] = (
            typeof(ImageLimitExceededException),
            raw =>
                raw.Set(259, 3, 52546)
                    .Set(278, 4, 160)
                    .Set(273, 4, [.. Enumerable.Repeat(8UL, 100)])
                    .Set(279, 4, [.. Enumerable.Repeat(64UL, 100)])
        ),
    };

    [Theory]
    [MemberData(nameof(Unread))]
    public void A_form_that_is_not_read_is_refused_before_a_frame_is_rented(string form)
    {
        (Type failure, Action<TiffTestDirectory> change) = s_unread[form];
        byte[] file = DngTestFile.Build(raw =>
        {
            raw.Set(256, 4, 16000).Set(257, 4, 16000).Set(278, 4, 16000);
            change(raw);
        });
        DecodeLimits limits = DecodeLimits.Default with { MaxInputBytes = 6399 };

        long requested = DngTestFile.Requested(() => Assert.Throws(failure, () => Frame(file, limits)));

        Assert.InRange(requested, 0, 4096);
    }

    // 16000x16000 samples of 16 bits in 64 bytes of Deflate, and in the lossless JPEG stream of a picture of 96x80.
    [Theory]
    [InlineData(8)]
    [InlineData(7)]
    public void A_picture_of_more_samples_than_its_bytes_can_hold_is_refused_before_a_frame_is_rented(int compression)
    {
        byte[] data = new byte[64];
        if (compression == 7)
        {
            byte[] jpeg = File.ReadAllBytes(RawCorpusCase.Get("ljpeg-1c").FilePath);
            RawSegmentLayout strip = DngTestFile.Layout(jpeg);
            data = jpeg.AsSpan((int)strip.Offsets[0], (int)strip.ByteCounts[0]).ToArray();
        }

        byte[] file = DngTestFile.Build(raw =>
            raw.Set(256, 4, 16000).Set(257, 4, 16000).Set(278, 4, 16000).Set(259, 3, (ulong)compression).Strip(data)
        );

        long requested = DngTestFile.Requested(() => Assert.Throws<MalformedFileException>(() => Frame(file)));

        Assert.InRange(requested, 0, 70_000);
    }

    // 10,000 tiles of one sample: 20,000 bytes of samples, 160,000 for the offsets and sizes, and over 65,536 to read a tile.
    [Theory]
    [InlineData(179_999, 0, 4096)]
    [InlineData(245_536, 180_000, 184_096)]
    public void The_lists_of_the_tiles_count_against_the_memory_limit(long limit, long least, long most)
    {
        byte[] file = DngTestFile.Build(raw =>
        {
            raw.Set(256, 4, 100).Set(257, 4, 100).Remove(273).Remove(278).Remove(279);
            raw.Set(322, 4, 1).Set(323, 4, 1);
            raw.Bytes(324, 1, [.. Enumerable.Repeat((byte)8, 10_000)]).Bytes(325, 1, [.. Enumerable.Repeat((byte)2, 10_000)]);
        });
        DecodeLimits limits = DecodeLimits.Default with { MaxDecompressedBytes = limit };

        long requested = DngTestFile.Requested(() => Assert.Throws<ImageLimitExceededException>(() => Frame(file, limits)));
        long forSize = DngTestFile.Requested(() => Assert.Equal(new(100, 100), DngTestFile.Size(file)));

        Assert.InRange(requested, least, most);
        Assert.InRange(forSize, 0, 4096);
        Frame(file, limits with { MaxDecompressedBytes = 250_000 });
    }

    // The tables of a stream of 32x32 grey samples and a comment of 60,000 bytes, which a decode holds beside the 2,048 bytes
    // of the frame and the 16 of its one strip's place.
    [Fact]
    public void The_shared_JPEG_tables_count_against_the_memory_limit()
    {
        byte[] whole = File.ReadAllBytes(RawCorpusCase.Get("lossy-jpeg-gray").FilePath);
        RawSegmentLayout strip = DngTestFile.Layout(whole);
        (byte[] tables, byte[] stream) = DngTestFile.SplitTables(whole.AsSpan((int)strip.Offsets[0], (int)strip.ByteCounts[0]));
        tables = [0xFF, 0xD8, 0xFF, 0xFE, 60_002 >> 8, 60_002 & 255, .. new byte[60_000], .. tables.AsSpan(2)];
        byte[] file = DngTestFile.Build(raw =>
            raw.Set(256, 4, (ulong)strip.SegmentWidth)
                .Set(257, 4, (ulong)strip.SegmentHeight)
                .Set(278, 4, (ulong)strip.SegmentHeight)
                .Set(258, 3, 8)
                .Set(259, 3, 34892)
                .Set(262, 3, 34892)
                .Bytes(347, 7, tables)
                .Strip(stream)
        );
        long held = strip.SegmentWidth * strip.SegmentHeight * 2 + 16 + tables.Length;
        DecodeLimits Limit(long bytes) => DecodeLimits.Default with { MaxDecompressedBytes = bytes };

        Assert.Throws<ImageLimitExceededException>(() => DngTestFile.Structure(file).ReadLayout(Limit(held - 1)));
        Assert.Throws<ImageLimitExceededException>(() => Frame(file, Limit(held + 100)));
        Frame(file, Limit(held + 1_000_000));
    }

    // Sides past 65,536 only where the picture has them too.
    [Theory]
    [InlineData(8, 65_536, true)]
    [InlineData(8, 65_552, false)]
    [InlineData(70_000, 70_000, true)]
    [InlineData(70_000, 70_016, false)]
    [InlineData(8, 4_294_967_280, false)]
    public void A_tile_far_larger_than_its_picture_is_refused(int picture, uint tile, bool read)
    {
        DecodeLimits limits = DecodeLimits.Default with { MaxWidth = 100_000, MaxHeight = 100_000 };
        RawSegmentLayout Layout(ushort side, ushort tileSide, ushort otherTileSide)
        {
            byte[] file = DngTestFile.Build(raw =>
                raw.Remove(278)
                    .Set(side, 4, (ulong)picture)
                    .Set(tileSide, 4, tile)
                    .Set(otherTileSide, 4, 16)
                    .Segments(
                        [
                            [0],
                        ],
                        true
                    )
            );
            return DngStructure
                .Read(ByteSource.FromMemory(file), RawCorpusCase.Context() with { Limits = limits })
                .ReadLayout(limits);
        }

        if (read)
        {
            Assert.Equal((int)tile, Layout(256, 322, 323).SegmentWidth);
            Assert.Equal((int)tile, Layout(257, 323, 322).SegmentHeight);
            return;
        }

        Assert.Throws<ImageLimitExceededException>(() => Layout(256, 322, 323));
        Assert.Throws<ImageLimitExceededException>(() => Layout(257, 323, 322));
    }

    // A codec decodes whole tiles: with a small JPEG XL stream for every tile, the first three layouts took 4 to 26 seconds.
    // The others lie on both sides of 1024x1024 pixels and of four times the picture's.
    [Theory]
    [InlineData(8, 992, 65_504, 16, 62, 1_000_000, false)]
    [InlineData(8, 6, 8_192, 8_192, 1, 1_000_000, false)]
    [InlineData(8, 3_200, 65_504, 16, 200, 268_435_456, false)]
    [InlineData(8, 6, 1_024, 1_024, 1, 48, true)]
    [InlineData(8, 6, 1_024, 1_040, 1, 268_435_456, false)]
    [InlineData(5_000, 5_000, 4_992, 4_992, 4, 25_000_000, true)]
    [InlineData(5_000, 5_000, 10_000, 10_000, 1, 25_000_000, true)]
    [InlineData(5_000, 5_000, 10_000, 10_016, 1, 25_000_000, false)]
    public void Tiles_of_many_times_the_pixels_of_their_picture_are_refused(
        int width,
        int height,
        uint tileWidth,
        uint tileLength,
        int tiles,
        long maxPixels,
        bool read
    )
    {
        byte[] file = DngTestFile.Build(raw =>
            raw.Remove(278)
                .Set(256, 4, (ulong)width)
                .Set(257, 4, (ulong)height)
                .Set(259, 3, 52546)
                .Long(322, tileWidth)
                .Long(323, tileLength)
                .Segments([.. Enumerable.Repeat(new byte[1], tiles)], tiles: true)
        );
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = maxPixels };

        if (read)
            Assert.Equal(tiles, DngTestFile.Structure(file).ReadLayout(limits).Offsets.Length);
        else
            Assert.Throws<ImageLimitExceededException>(() => Frame(file, limits));
    }

    [Fact]
    public void A_file_of_more_than_64_directories_is_refused()
    {
        byte[] File(int subIfds) =>
            DngTestFile.Build(raw => raw.Entry(330, 4, [.. Enumerable.Range(0, subIfds).Select(i => (ulong)(2 + i))]));

        Assert.Equal(new(DngTestFile.Width, DngTestFile.Height), DngTestFile.Size(File(63)));
        Assert.Throws<ImageLimitExceededException>(() => DngTestFile.Size(File(64)));
        Assert.Throws<ImageLimitExceededException>(() => DngTestFile.Size(File(65)));
    }

    [Fact]
    public void A_directory_of_more_than_4096_entries_is_refused()
    {
        byte[] File(int entries) =>
            DngTestFile.Build(raw =>
            {
                for (int tag = 60000; raw.Entries.Count < entries; tag++)
                    raw.Short((ushort)tag, 1);
            });

        Assert.Equal(new(DngTestFile.Width, DngTestFile.Height), DngTestFile.Size(File(4096)));
        long requested = DngTestFile.Requested(() =>
            Assert.Throws<ImageLimitExceededException>(() => DngTestFile.Size(File(4097)))
        );
        Assert.InRange(requested, 0, 4096);
    }

    [Theory]
    [InlineData(51008)]
    [InlineData(51009)]
    [InlineData(51022)]
    public void A_size_is_not_read_through_more_than_1024_opcodes(ushort list)
    {
        byte[] File(int opcodes) =>
            DngTestFile.Build(raw => raw.Opcodes(list, [.. Enumerable.Repeat((6, (uint[])[0, 0, 6, 8]), opcodes)]));

        Assert.Equal(new(DngTestFile.Width, DngTestFile.Height), DngTestFile.Size(File(1024)));
        Assert.Throws<ImageLimitExceededException>(() => DngTestFile.Size(File(1025)));
    }

    [Fact]
    public void A_refused_size_allocates_nothing()
    {
        byte[] file = File.ReadAllBytes(RawCorpusCase.Get("refuse-huge").FilePath);

        long requested = DngTestFile.Requested(() => Assert.Throws<ImageLimitExceededException>(() => Frame(file)));

        Assert.InRange(requested, 0, 4096);
    }

    [Fact]
    public void A_file_cut_at_any_byte_fails_with_a_format_exception()
    {
        byte[] file = DngTestFile.BuildWithPreview(
            (_, first) => first.Rationals(50728, 5000, 10000, 6250).Ascii(271, "Darkraise"),
            raw => raw.Set(50829, 4, 1, 1, 5, 7).Set(50720, 4, 4, 3).Opcodes(51009, (6, [0, 0, 4, 6]))
        );
        Assert.Equal(new(4, 3), DngTestFile.Size(file));

        for (int length = 0; length < file.Length; length++)
        {
            byte[] cut = file[..length];
            foreach (
                Action read in (Action[])
                    [() => DngTestFile.Size(cut), () => DngTestFile.Color(cut), () => DngTestFile.Previews(cut)]
            )
            {
                Exception? failure = Record.Exception(read);
                Assert.True(failure is null or FileFormatException, $"{length}: {failure}");
            }
        }
    }

    [Fact]
    public void A_frame_cut_at_any_byte_is_refused()
    {
        byte[] file = DngTestFile.Build();

        for (int length = 0; length < file.Length; length++)
        {
            byte[] cut = file[..length];
            Exception? failure = Record.Exception(() => Frame(cut));
            Assert.True(failure is FileFormatException, $"{length}: {failure}");
        }
    }

    public static TheoryData<string> Malformed => [.. s_malformed.Keys];

    public static TheoryData<string> Unsupported => [.. s_unsupported.Keys];

    private static readonly Dictionary<string, Action<TiffTestDirectory>> s_malformed = new()
    {
        ["no version"] = raw => raw.Remove(50706),
        ["no width"] = raw => raw.Remove(256),
        ["no height"] = raw => raw.Set(257, 4, 0),
        ["no pattern"] = raw => raw.Remove(33422),
        ["a pattern of another size"] = raw => raw.Set(33421, 3, 2, 3),
        ["a pattern without blue"] = raw => raw.Remove(33422).Bytes(33422, 1, [0, 1, 1, 0]),
        ["an active area past the picture"] = raw => raw.Set(50829, 4, 0, 0, 7, 8),
        ["an empty active area"] = raw => raw.Set(50829, 4, 3, 0, 3, 8),
        ["an active area of three numbers"] = raw => raw.Set(50829, 4, 0, 0, 6),
        ["a crop beside the active area"] = raw => raw.Set(50719, 4, 8, 0),
        ["a crop of no size"] = raw => raw.Set(50720, 4, 0, 6),
        ["a white at the black"] = raw => raw.Set(50714, 4, 5000).Set(50717, 4, 5000),
        ["a white below a delta"] = raw => raw.Set(50717, 4, 100).Rationals(50715, [.. Enumerable.Repeat(100_0000, 8)]),
        ["deltas of another width"] = raw => raw.Rationals(50715, 0, 0, 0),
        ["two blacks for four cells"] = raw => raw.Set(50713, 3, 2, 2).Set(50714, 4, 1, 2),
        ["a table of bytes"] = raw => raw.Bytes(50712, 1, [0, 1, 2]),
        ["no strips"] = raw => raw.Remove(273).Remove(279),
        ["too few strips"] = raw => raw.Set(278, 4, 2),
        ["strips of no rows"] = raw => raw.Set(278, 4, 0),
        ["an analog balance of zero"] = raw => raw.Rationals(50727, 10000, 0, 10000),
        ["a calibration of four numbers"] = raw => raw.Rationals(50723, 1, 0, 0, 1),
        ["a list cut in an opcode"] = raw => raw.Bytes(51009, 7, [0, 0, 0, 1, 0, 0, 0, 6]),
        ["a list of three bytes"] = raw => raw.Bytes(51009, 7, [0, 0, 0]),
        ["an opcode longer than its list"] = raw =>
            raw.Bytes(51009, 7, [0, 0, 0, 1, 0, 0, 0, 6, 1, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 16]),
        ["a trim past the picture"] = raw => raw.Opcodes(51009, (6, [0, 0, 7, 8])),
        ["a trim of three numbers"] = raw => raw.Opcodes(51009, (6, [0, 0, 6])),
        ["trims that leave nothing of the crop"] = raw =>
            raw.Opcodes(51022, (6, [0, 0, 1, 1])).Set(50719, 4, 4, 4).Set(50720, 4, 2, 2),
        ["a version of three bytes"] = raw => raw.Remove(50706).Bytes(50706, 1, [1, 4, 0]),
        ["a crop of one number"] = raw => raw.Set(50720, 4, 4),
        ["a crop that is not finite"] = raw => raw.Set(50719, 5, 1, 1),
        ["a pattern of no rows"] = raw => raw.Set(33421, 3, 0, 2),
        ["a black that is not finite"] = raw => raw.Set(50714, 5, 1),
        ["tiles of no width"] = raw =>
            raw.Remove(278).Remove(273).Remove(279).Set(322, 4, 0).Set(323, 4, 16).Set(324, 4, 8).Set(325, 4, 96),
        ["an interleave of no rows"] = raw => raw.Set(50975, 4, 0),
        ["blocks of no columns"] = raw => raw.Set(50974, 4, 2, 0),
        ["blocks higher than a strip"] = raw => raw.Set(50974, 4, 7, 2),
        ["a damaged Deflate strip"] = raw => raw.Set(259, 3, 8).Strip(Deflated(stream => stream.AsSpan(6, 6).Fill(0xFF))),
        ["a wrong Deflate checksum"] = raw => raw.Set(259, 3, 8).Strip(Deflated(stream => stream[^1] ^= 1)),
        ["a Deflate strip with a preset dictionary"] = raw => raw.Set(259, 3, 8).Strip(Deflated(stream => stream[1] |= 0x20)),
        ["a JPEG segment without an SOI marker"] = raw =>
            raw.Set(258, 3, 8).Set(259, 3, 34892).Bytes(347, 7, [0xFF, 0xD8, 0xFF, 0xD9]).Strip([0xFF, 0xC0, 0xFF, 0xD9]),
    };

    private static readonly Dictionary<string, Action<TiffTestDirectory>> s_unsupported = new()
    {
        ["a later backward version"] = raw => raw.Bytes(50707, 1, [1, 8, 0, 0]),
        ["a later version without a backward one"] = raw => raw.Remove(50706).Bytes(50706, 1, [1, 8, 0, 0]),
        ["no raw picture"] = raw => raw.Set(262, 3, 1),
        ["a mosaic of three samples"] = raw => raw.Set(277, 3, 3).Set(258, 3, 16, 16, 16),
        ["seven bits"] = raw => raw.Set(258, 3, 7),
        ["signed samples"] = raw => raw.Set(339, 3, 2),
        ["floats of eight bits"] = raw => raw.Set(258, 3, 8).Set(339, 3, 3),
        ["a table on floats"] = raw => raw.Set(258, 3, 32).Set(339, 3, 3).Short(50712, 0, 1),
        ["a stored list on floats"] = raw => raw.Set(258, 3, 32).Set(339, 3, 3).Opcodes(51008, (6, [0, 0, 6, 8])),
        ["another order of colours"] = raw => raw.Bytes(50710, 1, [1, 0, 2]),
        ["a pattern of nine rows"] = raw => raw.Set(33421, 3, 9, 1).Remove(33422).Bytes(33422, 1, [0, 1, 2, 0, 1, 2, 0, 1, 2]),
        ["a black pattern of nine columns"] = raw => raw.Set(50713, 3, 1, 9).Set(50714, 4, [.. Enumerable.Repeat(1UL, 9)]),
        ["channels of different depths"] = raw => raw.Set(262, 3, 34892).Set(277, 3, 3).Set(258, 3, 16, 8, 16),
        ["an unknown predictor"] = raw => raw.Set(259, 3, 8).Set(317, 3, 5),
        ["a lossless JPEG strip with subsampled components"] = raw =>
            raw.Set(259, 3, 7)
                .Strip(
                    new LosslessJpegStream
                    {
                        Width = 8,
                        Height = 6,
                        Components = 3,
                        FirstFactors = 0x21,
                    }.ToArray()
                ),
        ["a matrix of four colours"] = raw => raw.Rationals(50721, [.. Enumerable.Repeat(1, 12)]),
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void A_file_that_contradicts_itself_is_malformed(string change) =>
        Assert.Throws<MalformedFileException>(() => ReadAll(DngTestFile.Build(s_malformed[change])));

    [Theory]
    [MemberData(nameof(Unsupported))]
    public void A_form_the_reader_does_not_take_is_unsupported(string change) =>
        Assert.Throws<UnsupportedFormatException>(() => ReadAll(DngTestFile.Build(s_unsupported[change])));

    [Fact]
    public void A_side_past_the_range_of_an_integer_is_refused() =>
        Assert.Throws<ImageLimitExceededException>(() =>
            DngTestFile.Size(DngTestFile.Build(raw => raw.Set(256, 4, uint.MaxValue)))
        );

    // Whatever stands in one byte, the public decoder decodes the file or fails as it says it does.
    [Theory]
    [InlineData("uncompressed")]
    [InlineData("lossless JPEG")]
    [InlineData("Deflate")]
    [InlineData("opcodes")]
    public void A_file_with_any_byte_changed_fails_only_as_documented(string form)
    {
        byte[] file = DngTestFile.Build(raw =>
        {
            if (form == "lossless JPEG")
                raw.Set(259, 3, 7).Strip(RawLimitsTests.Flat(DngTestFile.Width, DngTestFile.Height));
            else if (form == "Deflate")
                raw.Set(259, 3, 8).Set(317, 3, 2).Strip(Deflated());
            else if (form == "opcodes")
                raw.Set(50713, 3, 2, 2)
                    .Set(50714, 4, 1, 2, 3, 4)
                    .Opcodes(51009, (6, [0, 0, 5, 7]))
                    .Opcodes(51022, (8, [0, 0, 5, 7, 0, 3, 1, 1, 1, 0, 0, 0x3FE00000, 0]));
        });
        DecodeLimits limits = DecodeLimits.Default with { MaxPixels = 1 << 20, MaxDecompressedBytes = 64 << 20 };
        Assert.Null(Failure());

        for (int at = 0; at < file.Length; at++)
        {
            byte sound = file[at];
            foreach (byte value in (byte[])[0, 1, 0x7F, 0x80, 0xFF, (byte)(sound ^ 1), (byte)(sound + 1), (byte)(sound ^ 0x10)])
            {
                file[at] = value;
                Exception? failure = Failure();
                Assert.True(failure is null or RawDecodeException or ImageLimitExceededException, $"{value} at {at}: {failure}");
            }

            file[at] = sound;
        }

        Exception? Failure() =>
            Record.Exception(() =>
            {
                using IByteSource source = ByteSource.FromMemory(file);
                using var sink = new BufferSink();
                new RawDecoder().DecodeCameraSpace(source, limits, sink);
            });
    }

    [Fact]
    public void A_directory_that_holds_itself_is_read_once()
    {
        // The offset takes the same room whatever it is, so the directory stays where the first build put it.
        var tiff = new TiffTestFile();
        TiffTestDirectory raw = tiff.Add(DngTestFile.RawDirectory(tiff)).Bytes(50706, 1, [1, 4, 0, 0]).Long(330, 0);
        tiff.Build();
        raw.Set(330, 4, (ulong)raw.Offset);
        byte[] file = tiff.Build();

        Assert.Single(DngFile.Open(ByteSource.FromMemory(file), RawCorpusCase.Context()).Directories);
        Assert.Equal(new(DngTestFile.Width, DngTestFile.Height), DngTestFile.Size(file));
    }

    [Fact]
    public void A_table_of_any_declared_length_is_refused_before_it_is_read()
    {
        byte[] file = DngTestFile.Build(raw => raw.Raw(50712, 3, 0x7FFFFFFF, 8));

        long requested = DngTestFile.Requested(() => Assert.ThrowsAny<FileFormatException>(() => DngTestFile.Size(file)));

        Assert.InRange(requested, 0, 4096);
    }

    [Fact]
    public void A_cancelled_read_stops()
    {
        var context = new RawDecodeContext(DecodeLimits.Default, 1, new CancellationToken(canceled: true));

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new DngReader().ReadSize(ByteSource.FromMemory(DngTestFile.Build()), context)
        );
    }

    // The samples of the 8x6 picture, compressed, with a change.
    private static byte[] Deflated(Action<byte[]>? change = null)
    {
        using var stream = new MemoryStream();
        using (var deflate = new ZLibStream(stream, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write([.. Enumerable.Range(0, DngTestFile.Width * DngTestFile.Height * 2).Select(i => (byte)(i * 7))]);
        byte[] data = stream.ToArray();
        change?.Invoke(data);
        return data;
    }

    private static void ReadAll(byte[] file)
    {
        DngTestFile.Size(file);
        DngTestFile.Color(file);
        Frame(file);
    }

    private static void Frame(byte[] file, DecodeLimits? limits = null) =>
        new DngReader()
            .ReadFrame(ByteSource.FromMemory(file), RawCorpusCase.Context() with { Limits = limits ?? DecodeLimits.Default })
            .Dispose();
}
