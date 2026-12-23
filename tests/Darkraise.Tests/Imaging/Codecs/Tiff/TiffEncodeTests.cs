using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// D12 and D13: each of the ten formats reads back exactly in each compression, the directory holds what D12 writes, and
// the metadata reads back through MetadataReader by TiffMetadataEmbedder's rules.
public sealed class TiffEncodeTests
{
    private static readonly byte[] Caption = [0x1C, 0x02, 0x78, 0x00, 0x05, .. "hello"u8];

    private static readonly byte[] Packet = Encoding.UTF8.GetBytes(
        "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta>"
    );

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, TiffCompression> Cases()
    {
        var data = new TheoryData<string, TiffCompression>();
        foreach (PixelFormat format in new TiffCodec().EncodeFormats)
        {
            foreach (TiffCompression compression in Enum.GetValues<TiffCompression>())
                data.Add(format.ToString(), compression);
        }

        return data;
    }

    public static TheoryData<TiffCompression> Compressions() => [.. Enum.GetValues<TiffCompression>()];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_format_reads_back_exactly_in_every_compression(string formatName, TiffCompression compression)
    {
        PixelFormat format = new TiffCodec().EncodeFormats.Single(f => f.ToString() == formatName);
        using PixelBuffer source = Pattern(37, 23, format, seed: 5);
        byte[] file = Encode(source, new TiffEncoderOptions { Compression = compression });

        (PixelFormat decoded, byte[] pixels) = TiffMappingTests.Decode(file);
        Assert.Equal(AsStored(format), decoded);
        Assert.Equal(Stored(source), pixels);

        bool alpha = format.AlphaMode != AlphaMode.None;
        int samples = format.ChannelCount;
        Dictionary<ushort, long[]> tags = Tags(file);
        Assert.True(file.AsSpan().StartsWith("II*\0"u8));
        Assert.Equal([37L], tags[TiffTags.ImageWidth]);
        Assert.Equal([23L], tags[TiffTags.ImageLength]);
        Assert.Equal(Enumerable.Repeat(format.SampleType == SampleType.UInt16 ? 16L : 8L, samples), tags[TiffTags.BitsPerSample]);
        Assert.Equal(
            [
                compression switch
                {
                    TiffCompression.None => 1L,
                    TiffCompression.Lzw => 5L,
                    TiffCompression.Zip => 8L,
                    _ => 32773L,
                },
            ],
            tags[TiffTags.Compression]
        );
        Assert.Equal([format.ColorModel == ColorModel.Gray ? 1L : 2L], tags[TiffTags.Photometric]);
        Assert.Equal([(long)samples], tags[TiffTags.SamplesPerPixel]);
        Assert.Equal([1L], tags[TiffTags.PlanarConfiguration]);
        Assert.Equal(compression is TiffCompression.Lzw or TiffCompression.Zip, tags.ContainsKey(TiffTags.Predictor));
        if (tags.TryGetValue(TiffTags.Predictor, out long[]? predictor))
            Assert.Equal([2L], predictor);
        Assert.Equal(alpha, tags.ContainsKey(TiffTags.ExtraSamples));
        if (alpha)
            Assert.Equal([2L], tags[TiffTags.ExtraSamples]);
        Assert.False(tags.ContainsKey(TiffTags.Orientation));
    }

    // 300 x 250 Rgba16 stores 2,400 bytes a row, 109 rows of which fit 256 KiB: strips of 109, 109 and 32 rows, written in
    // order after the directory. A row over 256 KiB is a strip of its own.
    [Theory]
    [MemberData(nameof(Compressions))]
    public void Strips_hold_about_256_KiB_of_rows(TiffCompression compression)
    {
        using PixelBuffer source = Pattern(300, 250, PixelFormat.Rgba16, seed: 7);
        byte[] file = Encode(source, new TiffEncoderOptions { Compression = compression });

        Dictionary<ushort, long[]> tags = Tags(file);
        Assert.Equal([109L], tags[TiffTags.RowsPerStrip]);
        long[] offsets = tags[TiffTags.StripOffsets];
        long[] counts = tags[TiffTags.StripByteCounts];
        Assert.Equal(3, offsets.Length);
        Assert.Equal(3, counts.Length);
        Assert.Equal(offsets[0] + counts[0], offsets[1]);
        Assert.Equal(offsets[1] + counts[1], offsets[2]);
        Assert.Equal(file.Length, offsets[2] + counts[2]);
        Assert.Equal(Stored(source), TiffMappingTests.Decode(file).Pixels);

        using PixelBuffer wide = Pattern(40_000, 2, PixelFormat.Rgba16, seed: 8);
        byte[] rows = Encode(wide, new TiffEncoderOptions { Compression = compression });
        Assert.Equal([1L], Tags(rows)[TiffTags.RowsPerStrip]);
        Assert.Equal(2, Tags(rows)[TiffTags.StripOffsets].Length);
        Assert.Equal(Stored(wide), TiffMappingTests.Decode(rows).Pixels);
    }

    // A run of 128 equal bytes is one packet, a longer one more, and a run of two stays inside the literal around it.
    [Fact]
    public void PackBits_packs_each_row_alone()
    {
        using PixelBuffer source = PixelBuffer.Allocate(260, 2, PixelFormat.Gray8);
        source.GetRow(0, 0).Fill(7);
        Span<byte> second = source.GetRow(0, 1);
        for (int x = 0; x < second.Length; x++)
            second[x] = (byte)(x % 3 == 0 ? 9 : x);
        second[10] = second[11] = 200;

        byte[] file = Encode(source, new TiffEncoderOptions { Compression = TiffCompression.PackBits });

        Dictionary<ushort, long[]> tags = Tags(file);
        ReadOnlySpan<byte> strip = file.AsSpan((int)tags[TiffTags.StripOffsets][0], (int)tags[TiffTags.StripByteCounts][0]);
        // Row 0: 128, 128 and 4 sevens as replicate packets; row 1 as literals of at most 128 bytes, the last of 4.
        Assert.True(strip.StartsWith((byte[])[129, 7, 129, 7, 253, 7, 127]));
        Assert.Equal(2 + 2 + 2 + (3 * 1) + 260, strip.Length);
        Assert.Equal(Stored(source), TiffMappingTests.Decode(file).Pixels);
    }

    [Fact]
    public void The_orientation_goes_to_tag_274_unless_it_is_1()
    {
        using PixelBuffer source = Pattern(4, 3, PixelFormat.Rgb8, seed: 1);
        Assert.False(Tags(Encode(source, new TiffEncoderOptions())).ContainsKey(TiffTags.Orientation));

        source.Orientation = 6;
        byte[] file = Encode(source, new TiffEncoderOptions());
        Assert.Equal([6L], Tags(file)[TiffTags.Orientation]);
        Assert.Equal(6, Identify(file).Orientation);
    }

    [Fact]
    public void Without_the_EXIF_block_s_resolution_the_file_says_96_dpi()
    {
        using PixelBuffer source = Pattern(4, 3, PixelFormat.Gray8, seed: 2);
        Assert.Equal((96.0, 96.0, 2L), Resolution(Encode(source, new TiffEncoderOptions())));

        var full = new TiffTestFile(little: false);
        full.Add(
            full.NewDirectory()
                .Rational(TiffTags.XResolution, 300, 1)
                .Rational(TiffTags.YResolution, 600, 2)
                .Short(TiffTags.ResolutionUnit, 3)
        );
        byte[] carried = Encode(source, new TiffEncoderOptions { Metadata = new ImageMetadata(Exif: full.Build()) });
        Assert.Equal((300.0, 300.0, 3L), Resolution(carried));

        var partial = new TiffTestFile();
        partial.Add(partial.NewDirectory().Rational(TiffTags.XResolution, 72, 1));
        byte[] mixed = Encode(source, new TiffEncoderOptions { Metadata = new ImageMetadata(Exif: partial.Build()) });
        Assert.Equal((72.0, 96.0, 2L), Resolution(mixed));
    }

    // The block's byte order, little or big: values arrive in the file's little-endian order, and an UNDEFINED value that
    // holds numbers or UTF-16 text in the block's order comes only from a block of that order.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Metadata_reads_back_through_MetadataReader_by_the_embedder_s_rules(bool blockLittle)
    {
        byte[] icc = [.. Enumerable.Range(0, 132).Select(i => (byte)(i * 7))];
        byte[] exif = ExifBlock(blockLittle);
        using PixelBuffer source = Pattern(5, 3, PixelFormat.Rgb8, seed: 3);
        byte[] file = Encode(
            source,
            new TiffEncoderOptions { Compression = TiffCompression.Zip, Metadata = new ImageMetadata(icc, exif, Packet, Caption) }
        );

        using IByteSource read = ByteSource.FromMemory(file);
        MetadataSet set = MetadataReader.Read(read, cancellationToken: Ct);
        Assert.Equal(icc, set.Icc!.Bytes.ToArray());
        Assert.Equal(Packet, set.ToBlocks().Xmp);
        Assert.Equal("hello"u8.ToArray(), Assert.Single(set.Iptc!.DataSets).Value.ToArray());

        ExifData written = set.Exif!;
        Assert.Equal("Darkraise", Ascii(written.Ifd0, ExifTags.Make));
        Assert.Equal("(c) the tests", Ascii(written.Ifd0, ExifTags.Copyright));
        Assert.Null(written.Ifd0.Find(ExifTags.FillOrder));
        Assert.Null(written.Ifd0.Find(ExifTags.DngVersion));
        Assert.Null(written.Ifd0.Find(ExifTags.Orientation));
        ExifDirectory exifIfd = written.ExifIfd!;
        Assert.True(exifIfd.Find(ExifTags.ExposureTime)!.TryGetRationals(out var exposure));
        Assert.Equal([(1u, 250u)], exposure);
        Assert.True(exifIfd.Find(ExifTags.PhotographicSensitivity)!.TryGetUInt16s(out ushort[] iso));
        Assert.Equal([400], iso);
        Assert.Equal("2026:12:22 10:00:00", Ascii(exifIfd, ExifTags.DateTimeOriginal));
        Assert.Null(exifIfd.Find(ExifTags.MakerNote));
        Assert.Equal(blockLittle, exifIfd.Find(ExifTags.Oecf) is not null);
        Assert.Equal(blockLittle, exifIfd.Find(ExifTags.UserComment) is not null);
        Assert.Equal("R98", Ascii(written.Interop!, ExifTags.InteroperabilityIndex));
        Assert.Equal("N", Ascii(written.Gps!, ExifTags.GpsLatitudeRef));

        // The codec's own reading gives the blocks back as they were given, IPTC without its padding.
        ImageInfo info = Identify(file);
        Assert.Equal(icc, info.IccProfile);
        Assert.Equal(Packet, info.Xmp);
        Assert.Equal(Caption, info.Iptc);
        Assert.NotNull(info.Exif);
    }

    [Fact]
    public void An_EXIF_block_that_does_not_parse_leaves_the_other_blocks_and_the_pixels_alone()
    {
        using PixelBuffer source = Pattern(5, 3, PixelFormat.Gray16, seed: 4);
        byte[] file = Encode(
            source,
            new TiffEncoderOptions { Metadata = new ImageMetadata(Exif: [.. "II*\0"u8, 0xF0, 0xFF, 0xFF, 0x7F], Xmp: Packet) }
        );

        ImageInfo info = Identify(file);
        Assert.Equal(Packet, info.Xmp);
        Assert.Null(info.Exif);
        Assert.Equal(Stored(source), TiffMappingTests.Decode(file).Pixels);
    }

    // 200 Exif tags that all name one 64 KiB value: carried whole they would be 12.8 MB from a 66 KiB block. The values
    // carried total at most the block's length, so one of them is.
    [Fact]
    public void Exif_values_that_share_their_bytes_are_carried_up_to_the_block_s_length()
    {
        const int Tags = 200;
        const int ValueBytes = 65_536;
        int exifIfd = 8 + 2 + 12 + 4;
        int value = exifIfd + 2 + (12 * Tags) + 4;
        var block = new byte[value + ValueBytes];
        "II*\0"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(10), ExifTags.ExifIfd);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(18), (uint)exifIfd);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(exifIfd), Tags);
        for (int i = 0; i < Tags; i++)
        {
            Span<byte> entry = block.AsSpan(exifIfd + 2 + (12 * i), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, (ushort)(0x1000 + i));
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], 7);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], ValueBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], (uint)value);
        }

        using PixelBuffer source = Pattern(2, 2, PixelFormat.Gray8, seed: 10);
        byte[] file = Encode(source, new TiffEncoderOptions { Metadata = new ImageMetadata(Exif: block) });

        Assert.True(file.Length < block.Length + 4096, $"{file.Length} bytes from a {block.Length}-byte block");
        using IByteSource read = ByteSource.FromMemory(file);
        ExifDirectory carried = MetadataReader.Read(read, cancellationToken: Ct).Exif!.ExifIfd!;
        Assert.Equal(0x1000, Assert.Single(carried.Entries).Tag);
    }

    // The same 200 tags in a big-endian block, their value UTF-16 text in the block's order, which the writer reads and
    // then leaves out. Reading each one would copy 12.8 MB from a 66 KiB block; the bytes read count against the block's
    // length whether the value is carried or not.
    [Fact]
    public void Exif_values_left_out_after_reading_count_against_the_block_s_length()
    {
        const int Tags = 200;
        const int ValueBytes = 65_536;
        int exifIfd = 8 + 2 + 12 + 4;
        int value = exifIfd + 2 + (12 * Tags) + 4;
        var block = new byte[value + ValueBytes];
        "MM\0*"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(10), ExifTags.ExifIfd);
        BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(18), (uint)exifIfd);
        BinaryPrimitives.WriteUInt16BigEndian(block.AsSpan(exifIfd), Tags);
        for (int i = 0; i < Tags; i++)
        {
            Span<byte> entry = block.AsSpan(exifIfd + 2 + (12 * i), 12);
            BinaryPrimitives.WriteUInt16BigEndian(entry, (ushort)(0x1000 + i));
            BinaryPrimitives.WriteUInt16BigEndian(entry[2..], 7);
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], ValueBytes);
            BinaryPrimitives.WriteUInt32BigEndian(entry[8..], (uint)value);
        }

        "UNICODE\0"u8.CopyTo(block.AsSpan(value));
        using PixelBuffer source = Pattern(2, 2, PixelFormat.Gray8, seed: 10);
        var options = new TiffEncoderOptions { Metadata = new ImageMetadata(Exif: block) };
        _ = Encode(source, options);

        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] file = Encode(source, options);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < 4 * block.Length, $"{allocated} bytes allocated for a {block.Length}-byte block");
        using IByteSource read = ByteSource.FromMemory(file);
        Assert.Null(MetadataReader.Read(read, cancellationToken: Ct).Exif?.ExifIfd);
    }

    [Fact]
    public void Plain_options_encode_LZW_with_their_metadata()
    {
        using PixelBuffer source = Pattern(6, 4, PixelFormat.Bgra8, seed: 6);
        using var output = new MemoryStream();
        new TiffCodec().Encode(
            [new EncodeFrame(source)],
            output,
            new EncoderOptions { Metadata = new ImageMetadata(Xmp: Packet) },
            Ct
        );

        byte[] file = output.ToArray();
        Assert.Equal([5L], Tags(file)[TiffTags.Compression]);
        Assert.Equal(Packet, Identify(file).Xmp);
    }

    [Fact]
    public void A_refused_encode_writes_nothing()
    {
        var codec = new TiffCodec();
        using PixelBuffer frame = Pattern(4, 4, PixelFormat.Rgb8, seed: 9);
        using PixelBuffer cmyk = PixelBuffer.Allocate(4, 4, PixelFormat.Cmyk8);
        (IEnumerable<EncodeFrame> Frames, EncoderOptions Options, string Message)[] refusals =
        [
            ([], new TiffEncoderOptions(), "no frame"),
            ([new EncodeFrame(frame), new EncodeFrame(frame)], new TiffEncoderOptions(), "single frame"),
            ([new EncodeFrame(cmyk)], new TiffEncoderOptions(), "Cmyk8"),
            ([new EncodeFrame(frame)], new TiffEncoderOptions { Compression = (TiffCompression)99 }, "99"),
        ];
        foreach ((IEnumerable<EncodeFrame> frames, EncoderOptions options, string message) in refusals)
        {
            using var output = new MemoryStream();
            var refused = Assert.Throws<ArgumentException>(() => codec.Encode(frames, output, options, Ct));
            Assert.Contains(message, refused.Message, StringComparison.Ordinal);
            Assert.Equal(0, output.Length);
        }
    }

    [Fact]
    public void The_token_is_checked_before_each_strip()
    {
        using PixelBuffer source = Pattern(300, 250, PixelFormat.Rgba16, seed: 3);
        var strips = new List<long>();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.EncodeStrip)
                strips.Add(value);
        };
        try
        {
            Encode(source, new TiffEncoderOptions());
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        Assert.Equal([0L, 1L, 2L], strips);

        using var cancel = new CancellationTokenSource();
        using var output = new MemoryStream();
        TiffCheckpoints.Hook = (_, value) =>
        {
            if (value == 1)
                cancel.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                new TiffCodec().Encode([new EncodeFrame(source)], output, new TiffEncoderOptions(), cancel.Token)
            );
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        Assert.Equal(0, output.Length);
    }

    private static byte[] Encode(PixelBuffer source, TiffEncoderOptions options)
    {
        using var output = new MemoryStream();
        new TiffCodec().Encode([new EncodeFrame(source)], output, options, Ct);
        return output.ToArray();
    }

    private static ImageInfo Identify(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new TiffCodec().Identify(source, DecodeLimits.Default, Ct);
    }

    // Samples from a fixed seed, alpha included, so every channel and depth carries changing values.
    private static PixelBuffer Pattern(int width, int height, PixelFormat format, int seed)
    {
        var buffer = PixelBuffer.Allocate(width, height, format);
        var random = new Random(seed);
        for (int y = 0; y < height; y++)
            random.NextBytes(buffer.GetRow(0, y));
        return buffer;
    }

    private static PixelFormat AsStored(PixelFormat format) =>
        format == PixelFormat.Bgra8 ? PixelFormat.Rgba8
        : format == PixelFormat.Bgra16 ? PixelFormat.Rgba16
        : format;

    // The buffer's rows packed, BGR turned to RGB as the file stores it.
    private static byte[] Stored(PixelBuffer buffer)
    {
        int bytes = buffer.Format.SampleType == SampleType.UInt16 ? 2 : 1;
        int pixel = buffer.Format.ChannelCount * bytes;
        var packed = new byte[buffer.Width * pixel * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
        {
            Span<byte> row = packed.AsSpan(y * buffer.Width * pixel, buffer.Width * pixel);
            buffer.GetRow(0, y)[..row.Length].CopyTo(row);
            if (buffer.Format.ChannelOrder != ChannelOrder.Bgr)
                continue;
            for (int x = 0; x < row.Length; x += pixel)
            {
                for (int b = 0; b < bytes; b++)
                    (row[x + b], row[x + (2 * bytes) + b]) = (row[x + (2 * bytes) + b], row[x + b]);
            }
        }

        return packed;
    }

    // Page 0's integer tags, each as its values.
    private static Dictionary<ushort, long[]> Tags(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        TiffReader reader = TiffReader.Open(
            source,
            0,
            new ContainerLimits(4, 4, long.MaxValue, long.MaxValue),
            TiffHeaderRules.Tiff
        );
        var tags = new Dictionary<ushort, long[]>();
        foreach (TiffEntry entry in reader.ReadIfd(reader.FirstIfdOffset).Entries)
        {
            if (entry.Type is 1 or 3 or 4)
                tags.Add(entry.Tag, reader.ReadInt64s(entry));
        }

        return tags;
    }

    private static (double X, double Y, long Unit) Resolution(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        TiffReader reader = TiffReader.Open(
            source,
            0,
            new ContainerLimits(4, 4, long.MaxValue, long.MaxValue),
            TiffHeaderRules.Tiff
        );
        TiffIfd ifd = reader.ReadIfd(reader.FirstIfdOffset);
        return (
            reader.ReadDoubles(ifd.Find(TiffTags.XResolution)!.Value)[0],
            reader.ReadDoubles(ifd.Find(TiffTags.YResolution)!.Value)[0],
            reader.ReadInt64s(ifd.Find(TiffTags.ResolutionUnit)!.Value)[0]
        );
    }

    private static string Ascii(ExifDirectory directory, ushort tag)
    {
        Assert.True(directory.Find(tag)!.TryGetAscii(out string value));
        return value;
    }

    // An EXIF block with IFD0 entries the rules carry (Make, Copyright) and leave (FillOrder, DNGVersion, Orientation),
    // and Exif, GPS and Interop directories, the Exif one with a maker note and UNDEFINED values in the block's order.
    private static byte[] ExifBlock(bool little)
    {
        var block = new TiffTestFile(little);
        TiffTestDirectory interop = block.NewDirectory().Ascii(ExifTags.InteroperabilityIndex, "R98");
        TiffTestDirectory exif = block
            .NewDirectory()
            .Rational(ExifTags.ExposureTime, 1, 250)
            .Short(ExifTags.PhotographicSensitivity, 400)
            .Ascii(ExifTags.DateTimeOriginal, "2026:12:22 10:00:00")
            .Bytes(ExifTags.Oecf, 7, [0, 2, 0, 1, 1, 2, 3, 4])
            .Bytes(ExifTags.UserComment, 7, [.. "UNICODE\0"u8, .. (little ? "h\0i\0"u8 : "\0h\0i"u8)])
            .Bytes(ExifTags.MakerNote, 7, [1, 2, 3, 4, 5, 6])
            .Pointer(ExifTags.InteropIfd, interop);
        TiffTestDirectory gps = block.NewDirectory().Ascii(ExifTags.GpsLatitudeRef, "N");
        block.Add(
            block
                .NewDirectory()
                .Ascii(ExifTags.Make, "Darkraise")
                .Short(ExifTags.FillOrder, 2)
                .Short(ExifTags.Orientation, 8)
                .Ascii(ExifTags.Copyright, "(c) the tests")
                .Pointer(ExifTags.ExifIfd, exif)
                .Pointer(ExifTags.GpsIfd, gps)
                .Bytes(ExifTags.DngVersion, 1, [1, 4, 0, 0])
        );
        return block.Build();
    }
}
