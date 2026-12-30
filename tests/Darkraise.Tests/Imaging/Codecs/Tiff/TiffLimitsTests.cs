using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// D14's caps on what Identify reads: each is hit by a file that would read or allocate past it without the cap.
public sealed class TiffLimitsTests
{
    [Fact]
    public void More_directories_than_MaxFrames_fail_the_file_empty_ones_included()
    {
        var limits = new DecodeLimits { MaxFrames = 3 };
        Assert.Equal(3, TiffIdentifyTests.Identify(Pages(3, emptyAfter: false), limits).FrameCount);
        Assert.Throws<ImageLimitExceededException>(() => TiffIdentifyTests.Identify(Pages(4, emptyAfter: false), limits));

        // An empty directory ends the chain, but it is a directory read, so it counts.
        Assert.Throws<ImageLimitExceededException>(() => TiffIdentifyTests.Identify(Pages(3, emptyAfter: true), limits));
        Assert.Equal(2, TiffIdentifyTests.Identify(Pages(2, emptyAfter: true), limits).FrameCount);
    }

    [Fact]
    public void A_chain_of_tiny_directories_stops_at_the_default_MaxFrames()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(1, 1));
        for (int i = 0; i < DecodeLimits.Default.MaxFrames; i++)
            tiff.Add(tiff.NewDirectory().Short(254, 0));

        var refused = Assert.Throws<ImageLimitExceededException>(() => TiffIdentifyTests.Identify(tiff.Build()));
        Assert.Contains("MaxFrames", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Overlapping_full_directories_are_stopped_by_the_parsed_entry_total()
    {
        byte[] file = OverlappingDirectories(400);
        var refused = Assert.Throws<ImageLimitExceededException>(() => TiffIdentifyTests.Identify(file));
        Assert.Contains("MaxMetadataBytes", refused.Message, StringComparison.Ordinal);

        // Without the total the walk reads every directory, 400 times the same 49 KB of entries.
        var unbounded = new DecodeLimits { MaxMetadataBytes = long.MaxValue };
        Assert.Throws<MalformedFileException>(() => TiffIdentifyTests.Identify(file, unbounded));
        int directories = 0;
        TiffCheckpoints.Hook = (checkpoint, _) => directories += checkpoint == TiffCheckpoint.Directory ? 1 : 0;
        try
        {
            Assert.ThrowsAny<FileFormatException>(() => TiffIdentifyTests.Identify(file, unbounded));
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        Assert.Equal(401, directories);
    }

    [Fact]
    public void More_than_16_samples_a_pixel_are_refused()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(1, 1, samples: 17));

        var refused = Assert.Throws<ImageLimitExceededException>(() => TiffIdentifyTests.Identify(tiff.Build()));
        Assert.Contains("SamplesPerPixel 17", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(70_000, 1)]
    [InlineData(1, 70_000)]
    [InlineData(20_000, 20_000)]
    public void A_page_past_an_image_limit_is_refused(int width, int height)
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.NewDirectory().Long(256, (uint)width).Long(257, (uint)height).Short(262, 1).Long(273, 8).Long(279, 1));

        Assert.Throws<ImageLimitExceededException>(() => TiffIdentifyTests.Identify(tiff.Build()));
    }

    [Theory]
    [InlineData(65_536u, 16u, false)]
    [InlineData(65_552u, 16u, true)]
    [InlineData(16u, 65_552u, true)]
    public void A_tile_side_is_limited_to_the_image_limit_rounded_up_to_16(uint tileWidth, uint tileLength, bool refused)
    {
        var tiff = new TiffTestFile();
        tiff.Add(
            tiff.NewDirectory()
                .Long(256, 1)
                .Long(257, 1)
                .Short(262, 1)
                .Long(322, tileWidth)
                .Long(323, tileLength)
                .Long(324, 8)
                .Long(325, 1)
        );
        byte[] file = tiff.Build();

        if (refused)
            Assert.Throws<ImageLimitExceededException>(() => TiffIdentifyTests.Identify(file));
        else
            Assert.Equal(1, TiffIdentifyTests.Identify(file).Width);
    }

    [Fact]
    public void Metadata_past_MaxMetadataBytes_fails_the_file()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(2, 2)).Bytes(34675, 7, new byte[1000]);
        byte[] file = tiff.Build();

        Assert.Equal(1000, TiffIdentifyTests.Identify(file, new DecodeLimits { MaxMetadataBytes = 1000 }).IccProfile!.Length);
        Assert.Throws<ImageLimitExceededException>(() =>
            TiffIdentifyTests.Identify(file, new DecodeLimits { MaxMetadataBytes = 999 })
        );
    }

    [Fact]
    public void Cancellation_is_checked_for_each_directory()
    {
        byte[] file = Pages(3, emptyAfter: false);
        var seen = new List<long>();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.Directory)
                seen.Add(value);
        };
        try
        {
            TiffIdentifyTests.Identify(file);
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        Assert.Equal([0L, 1L, 2L], seen);

        using var cancellation = new CancellationTokenSource();
        TiffCheckpoints.Hook = (_, value) =>
        {
            if (value == 1)
                cancellation.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => TiffIdentifyTests.Identify(file, null, cancellation.Token));
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }
    }

    [Fact]
    public void A_file_cut_anywhere_fails_with_a_file_format_exception_only()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(5, 3, samples: 3, photometric: 2))
            .Ascii(305, "darkraise")
            .Bytes(700, 1, "<x:xmpmeta xmlns:x='adobe:ns:meta/'/>"u8.ToArray())
            .Pointer(34665, tiff.NewDirectory().Ascii(36867, "2026:12:22 10:00:00"));
        tiff.Add(tiff.Page(2, 2));
        byte[] whole = tiff.Build();

        for (int length = 0; length < whole.Length; length++)
        {
            try
            {
                TiffIdentifyTests.Identify(whole[..length]);
            }
            catch (FileFormatException e)
                when (e is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException) { }
        }
    }

    [Fact]
    public void A_page_whose_pixels_and_strip_table_pass_MaxDecompressedBytes_is_refused_before_allocating()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(100, 100));
        byte[] file = tiff.Build();

        // 10,000 delivered bytes and 16 bytes to locate the one strip.
        TiffMappingTests.Decode(file, new DecodeLimits { MaxDecompressedBytes = 10_016 });
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            var refused = Assert.Throws<ImageLimitExceededException>(() =>
                TiffMappingTests.Decode(file, new DecodeLimits { MaxDecompressedBytes = 10_015 })
            );
            Assert.Contains("MaxDecompressedBytes", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.True(largest < 1_000, $"{largest} bytes were asked for before the refusal.");
    }

    [Fact]
    public void A_page_is_charged_what_it_stores_when_that_passes_what_it_delivers()
    {
        // Sixteen 32-bit samples a pixel delivered as one gray float: 6,400 bytes decompressed for 400 delivered.
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(100, 1, bitsPerSample: 32, samples: 16));
        byte[] file = tiff.Build();

        Assert.Equal(400, TiffMappingTests.Decode(file, new DecodeLimits { MaxDecompressedBytes = 6_416 }).Pixels.Length);
        var refused = Assert.Throws<ImageLimitExceededException>(() =>
            TiffMappingTests.Decode(file, new DecodeLimits { MaxDecompressedBytes = 6_415 })
        );
        Assert.Contains("MaxDecompressedBytes", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Strips_that_share_one_range_are_charged_to_MaxInputBytes_each_time_they_are_read()
    {
        byte[] file = SharedStrips(width: 4096, strips: 8);
        Assert.Equal(PixelFormat.Gray8, TiffMappingTests.Decode(file).Format);

        // Eight reads of the same 4,096 bytes: the fifth passes 16 KiB.
        var refused = Assert.Throws<ImageLimitExceededException>(() =>
            TiffMappingTests.Decode(file, new DecodeLimits { MaxInputBytes = 16_384 })
        );
        Assert.Contains("MaxInputBytes", refused.Message, StringComparison.Ordinal);
        Assert.Contains("strip 4", refused.Message, StringComparison.Ordinal);
    }

    // A JPEGTables that runs past the file is ignored, as libtiff ignores it, and charged nothing: a BigTIFF count of
    // 2^63 taken as a charge would turn the MaxInputBytes total negative for the rest of the call.
    [Fact]
    public void A_JPEGTables_that_runs_past_the_file_is_ignored_without_a_charge()
    {
        byte[] stream;
        using (PixelBuffer gray = PixelBuffer.Allocate(8, 8, PixelFormat.Gray8))
        using (var output = new MemoryStream())
        {
            new Darkraise.Imaging.Codecs.Jpeg.JpegCodec().Encode(
                [new EncodeFrame(gray)],
                output,
                new EncoderOptions(),
                CancellationToken.None
            );
            stream = output.ToArray();
        }

        var tiff = new TiffTestFile(bigTiff: true);
        tiff.Add(tiff.Page(8, 64))
            .Remove(259)
            .Short(259, 7)
            .Remove(278)
            .Long(278, 8)
            .Raw(347, 7, 1UL << 63, 16)
            .Segments([.. Enumerable.Repeat(stream, 8)]);
        byte[] file = tiff.Build();
        Assert.Equal(PixelFormat.Gray8, TiffMappingTests.Decode(file).Format);

        var refused = Assert.Throws<ImageLimitExceededException>(() =>
            TiffMappingTests.Decode(file, new DecodeLimits { MaxInputBytes = 4 * stream.Length })
        );
        Assert.Contains("strip 4", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_read_total_takes_no_negative_charge_and_cannot_overflow()
    {
        var budget = new TiffBudget(new DecodeLimits { MaxInputBytes = long.MaxValue });
        Assert.Throws<ArgumentOutOfRangeException>(() => budget.Read(-1, "a negative read"));
        budget.Read(long.MaxValue - 10, "a first read");
        Assert.Throws<ImageLimitExceededException>(() => budget.Read(100, "a second read"));
    }

    [Fact]
    public void Cancellation_is_checked_before_each_band_of_rows()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(1, 600));
        byte[] file = tiff.Build();
        var bands = new List<long>();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.Band)
                bands.Add(value);
        };
        try
        {
            TiffMappingTests.Decode(file);
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        Assert.Equal([0L, 256L, 512L], bands);

        using var cancellation = new CancellationTokenSource();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.Band && value == 256)
                cancellation.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                TiffMappingTests.Decode(file, cancellationToken: cancellation.Token)
            );
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }
    }

    [Fact]
    public void A_page_of_1x1_tiles_is_refused_before_its_tile_arrays_are_allocated()
    {
        // 4,096 tiles: 4,096 bytes stored and delivered, and 16 bytes to locate each tile.
        byte[] file = Tiled(64, 64, 1, 1, _ => [0]);
        TiffMappingTests.Decode(file, new DecodeLimits { MaxDecompressedBytes = 69_632 });
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            var refused = Assert.Throws<ImageLimitExceededException>(() =>
                TiffMappingTests.Decode(file, new DecodeLimits { MaxDecompressedBytes = 69_631 })
            );
            Assert.Contains("4096 tiles", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.True(largest < 1_000, $"{largest} bytes were asked for before the refusal.");
    }

    [Fact]
    public void A_giant_tile_on_a_1x1_image_is_charged_every_row_it_stores()
    {
        byte[] tile = new byte[1024 * 1024];
        tile[0] = 77;
        byte[] file = Tiled(1, 1, 1024, 1024, _ => tile);

        Assert.Equal((byte[])[77], TiffMappingTests.Decode(file, new DecodeLimits { MaxDecompressedBytes = 1_048_592 }).Pixels);
        var refused = Assert.Throws<ImageLimitExceededException>(() =>
            TiffMappingTests.Decode(file, new DecodeLimits { MaxDecompressedBytes = 1_048_591 })
        );
        Assert.Contains("decompresses to 1048576 bytes", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancellation_is_checked_before_each_tile()
    {
        byte[] file = Tiled(4, 4, 2, 2, t => [.. Enumerable.Repeat((byte)t, 4)]);
        var tiles = new List<long>();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.Tile)
                tiles.Add(value);
        };
        try
        {
            Assert.Equal((byte[])[0, 0, 1, 1, 0, 0, 1, 1, 2, 2, 3, 3, 2, 2, 3, 3], TiffMappingTests.Decode(file).Pixels);
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        Assert.Equal([0L, 1L, 2L, 3L], tiles);

        using var cancellation = new CancellationTokenSource();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.Tile && value == 2)
                cancellation.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                TiffMappingTests.Decode(file, cancellationToken: cancellation.Token)
            );
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }
    }

    [Fact]
    public void Cancellation_is_checked_before_each_band_of_a_tall_tile_rows_below_the_image_included()
    {
        // A 1x1 image in one 16x1024 tile: a stored row of 16 bytes, so a band of 256 rows.
        byte[] file = Tiled(1, 1, 16, 1024, _ => new byte[16 * 1024]);
        var bands = new List<long>();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.Band)
                bands.Add(value);
        };
        try
        {
            TiffMappingTests.Decode(file);
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        Assert.Equal([256L, 512L, 768L], bands);

        using var cancellation = new CancellationTokenSource();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.Band && value == 512)
                cancellation.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                TiffMappingTests.Decode(file, cancellationToken: cancellation.Token)
            );
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }
    }

    // A gray page of tiles, the bytes of each given by its index.
    private static byte[] Tiled(int width, int height, int tileWidth, int tileHeight, Func<int, byte[]> tile)
    {
        int count = ((width + tileWidth - 1) / tileWidth) * ((height + tileHeight - 1) / tileHeight);
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(width, height))
            .Remove(278)
            .Long(322, (uint)tileWidth)
            .Long(323, (uint)tileHeight)
            .Segments([.. Enumerable.Range(0, count).Select(tile)], tiles: true);
        return tiff.Build();
    }

    // A gray page of one row a strip whose strips all name the same width bytes.
    private static byte[] SharedStrips(int width, int strips)
    {
        const int Entries = 9;
        int arrays = 8 + 2 + (Entries * 12) + 4;
        int data = arrays + (2 * strips * 4);
        var file = new byte[data + width];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(8), Entries);
        (ushort Tag, ushort Type, uint Count, uint Value)[] entries =
        [
            (256, 4, 1, (uint)width),
            (257, 4, 1, (uint)strips),
            (258, 3, 1, 8),
            (259, 3, 1, 1),
            (262, 3, 1, 1),
            (273, 4, (uint)strips, (uint)arrays),
            (277, 3, 1, 1),
            (278, 4, 1, 1),
            (279, 4, (uint)strips, (uint)(arrays + (strips * 4))),
        ];
        for (int i = 0; i < Entries; i++)
        {
            Span<byte> entry = file.AsSpan(10 + (i * 12), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, entries[i].Tag);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], entries[i].Type);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], entries[i].Count);
            if (entries[i].Type == 3)
                BinaryPrimitives.WriteUInt16LittleEndian(entry[8..], (ushort)entries[i].Value);
            else
                BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], entries[i].Value);
        }

        for (int s = 0; s < strips; s++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(arrays + (s * 4)), (uint)data);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(arrays + (strips * 4) + (s * 4)), (uint)width);
        }

        return file;
    }

    // count pages of one row each, chained, then an empty directory when asked.
    private static byte[] Pages(int count, bool emptyAfter)
    {
        var tiff = new TiffTestFile();
        for (int i = 0; i < count; i++)
            tiff.Add(tiff.Page(4, 1));
        if (emptyAfter)
            tiff.Add(tiff.NewDirectory());
        return tiff.Build();
    }

    // Directories of 4,096 entries at 12-byte steps, each table overlapping the next: directory i's next-directory
    // field falls in record i + 4096 and names directory i + 1, so the file holds count directories and a last
    // one whose table runs past the end.
    private static byte[] OverlappingDirectories(int count)
    {
        const int Base = 8;
        const int Entries = 4096;
        int records = Entries + count;
        var file = new byte[Base + (records * 12)];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), Base);
        for (int r = 0; r < records; r++)
        {
            Span<byte> record = file.AsSpan(Base + (r * 12), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(record, Entries);
            if (r >= Entries)
                BinaryPrimitives.WriteUInt32LittleEndian(record[2..], (uint)(Base + (12 * (r - Entries + 1))));
        }

        return file;
    }

    // D14: a progressive JPEG segment's coefficients are held beside the page's rows and each is checked against the
    // limit, so the two come out of one MaxDecompressedBytes: a 64x64 4:2:0 page charges 12,304 bytes (its RGB rows and
    // 16 for its one segment) and its coefficient store takes 12,288 more. Each alone against the limit admitted 12,304.
    [Fact]
    public void A_progressive_JPEG_segment_s_store_counts_beside_its_page()
    {
        var tiff = new TiffTestFile();
        tiff.AddProgressiveJpegPage(64);
        byte[] file = tiff.Build();

        long low = SmallestLimit(file);

        Assert.Equal(12_304 + 12_288, low);
        var refused = Assert.Throws<ImageLimitExceededException>(() => Decodes(file, low - 1, rethrow: true));
        Assert.Contains("whole-segment store", refused.Message, StringComparison.Ordinal);
        Assert.Contains($"limit is {low - 1}", refused.Message, StringComparison.Ordinal);
    }

    // D14: a tiled page's band is a whole row of tiles, which its charge covers, and a JPEG tile's decoded samples come
    // beside it until the tile closes, so they are counted from the same MaxDecompressedBytes as the page and the
    // coefficient store: a 64x64 4:2:0 page of one tile needs its page's 12,304 bytes, its tile's 12,288 and its store's
    // 12,288. Without the tile's own count it admitted 24,592.
    [Fact]
    public void A_JPEG_tile_s_decoded_samples_count_beside_its_page_and_store()
    {
        var tiff = new TiffTestFile();
        tiff.AddProgressiveJpegPage(64, tiled: true);
        byte[] file = tiff.Build();

        long low = SmallestLimit(file);

        Assert.Equal(12_304 + 12_288 + 12_288, low);
        var store = Assert.Throws<ImageLimitExceededException>(() => Decodes(file, low - 1, rethrow: true));
        Assert.Contains("whole-segment store", store.Message, StringComparison.Ordinal);
        var samples = Assert.Throws<ImageLimitExceededException>(() => Decodes(file, 12_304 + 12_288 - 1, rethrow: true));
        Assert.Contains("tile 0: its decoded JPEG samples", samples.Message, StringComparison.Ordinal);
    }

    // The smallest MaxDecompressedBytes the decode of file accepts, by bisection.
    private static long SmallestLimit(byte[] file)
    {
        long low = 1;
        long high = 1 << 20;
        while (low < high)
        {
            long limit = (low + high) / 2;
            if (Decodes(file, limit))
                high = limit;
            else
                low = limit + 1;
        }

        return low;
    }

    private static bool Decodes(byte[] file, long maxDecompressedBytes, bool rethrow = false)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        try
        {
            _ = new TiffCodec().Decode(
                source,
                new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = maxDecompressedBytes } },
                sink,
                CancellationToken.None
            );
            return true;
        }
        catch (ImageLimitExceededException) when (!rethrow)
        {
            return false;
        }
    }

    // D9 and D14: a progressive frame allocates its whole image before the sink learns its size, so a JPEG segment's
    // frame is checked against the segment first. The page's last strip may hold a frame as tall as a whole strip,
    // and no taller.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_JPEG_segment_claiming_a_huge_progressive_frame_is_refused_before_allocating(bool tile)
    {
        // SOI, a progressive SOF2 of 16000x16000 gray pixels, an SOS, a little data and EOI.
        byte[] stream =
        [
            0xFF,
            0xD8,
            0xFF,
            0xC2,
            0x00,
            0x0B,
            0x08,
            0x3E,
            0x80,
            0x3E,
            0x80,
            0x01,
            0x01,
            0x11,
            0x00,
            0xFF,
            0xDA,
            0x00,
            0x08,
            0x01,
            0x01,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0x00,
            0xFF,
            0xD9,
        ];
        var tiff = new TiffTestFile();
        TiffTestDirectory page = tiff.Add(tiff.Page(16, tile ? 16 : 4)).Remove(259).Short(259, 7);
        if (tile)
            page.Long(322, 16).Long(323, 16).Segments([stream], tiles: true);
        else
            page.Strip(stream);
        byte[] file = tiff.Build();

        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            var refused = Assert.Throws<MalformedFileException>(() => TiffMappingTests.Decode(file));
            Assert.Contains("16000x16000", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.True(largest < 1 << 20, $"{largest} bytes were asked for before the refusal.");
    }

    // D14: a JPEG strip or tile is decoded whole, so it holds at most the larger of MaxPixels and 1,048,576 pixels. A
    // strip never holds more than its page, which CheckImage admitted; a tile can, by reaching past the image. This one
    // is a whole 1040x1040 gray JPEG on a 16x16 page, a frame as large as the tile, which D9's check accepts, so without
    // the cap its 1,081,600 bytes of samples would be rented and decoded.
    [Theory]
    [InlineData(256, 1_048_576)]
    [InlineData(1_081_599, 1_081_599)]
    public void A_JPEG_tile_past_the_segment_pixel_cap_is_refused_before_allocating(long maxPixels, long cap)
    {
        byte[] file = LargeJpegTile();
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            var refused = Assert.Throws<ImageLimitExceededException>(() =>
                TiffMappingTests.Decode(file, DecodeLimits.Default with { MaxPixels = maxPixels })
            );
            Assert.Contains($"a JPEG strip or tile is limited to {cap} pixels", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.True(largest < 1 << 20, $"{largest} bytes were asked for before the refusal.");
    }

    [Fact]
    public void A_JPEG_tile_of_MaxPixels_pixels_decodes() =>
        Assert.Equal(
            16 * 16,
            TiffMappingTests.Decode(LargeJpegTile(), DecodeLimits.Default with { MaxPixels = 1_081_600 }).Pixels.Length
        );

    private static byte[] LargeJpegTile()
    {
        byte[] stream;
        using (PixelBuffer gray = PixelBuffer.Allocate(1040, 1040, PixelFormat.Gray8))
        using (var output = new MemoryStream())
        {
            new Darkraise.Imaging.Codecs.Jpeg.JpegCodec().Encode(
                [new EncodeFrame(gray)],
                output,
                new EncoderOptions(),
                CancellationToken.None
            );
            stream = output.ToArray();
        }

        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(16, 16)).Remove(259).Short(259, 7).Long(322, 1040).Long(323, 1040).Segments([stream], tiles: true);
        return tiff.Build();
    }
}
